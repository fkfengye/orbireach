package application

import (
	"context"
	"net"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strconv"
	"sync/atomic"
	"testing"
	"time"
	"universalremote/internal/adapters/certificateissuer"
	"universalremote/internal/adapters/identitytls"
	"universalremote/internal/adapters/persistence"
	"universalremote/internal/domain"
	"universalremote/internal/ports"
)

type countedStatusBinder struct {
	inner                 ports.StatusConnectionBinder
	bound, closed, checks atomic.Int32
}
type countedStatusLease struct {
	inner  ports.StatusConnection
	parent *countedStatusBinder
}

func (b *countedStatusBinder) BindStatusConnection(p ports.VerifiedPeerProof) (ports.StatusConnection, error) {
	l, e := b.inner.BindStatusConnection(p)
	if e != nil {
		return nil, e
	}
	b.bound.Add(1)
	return &countedStatusLease{l, b}, nil
}
func (l *countedStatusLease) Check() error {
	e := l.inner.Check()
	if e == nil {
		l.parent.checks.Add(1)
	}
	return e
}
func (l *countedStatusLease) Execute(c ports.DirectoryCommand) (ports.DirectoryResponse, error) {
	return l.inner.(ports.DirectoryConnection).Execute(c)
}
func (l *countedStatusLease) Close() { l.inner.Close(); l.parent.closed.Add(1) }

func TestNativeIdentityLogin(t *testing.T) {
	probe := os.Getenv("ORBIREACH_WINDOWS_IDENTITY_LOGIN_PROBE")
	if runtime.GOOS != "windows" || probe == "" {
		t.Skip("run desktop/test-identity-login.ps1")
	}
	now := time.Now()
	serviceCA := makeLabCA(t, now, 711)
	clientCA := makeLabCA(t, now, 712)
	server := serviceCA.issue(t, now, 713, true)
	issuer, e := certificateissuer.New(clientCA.cert, clientCA.key)
	if e != nil {
		t.Fatal(e)
	}
	dir := filepath.Dir(probe)
	temp := t.TempDir()
	ledger, e := persistence.InitializeCertificateLedger(filepath.Join(temp, "ledger"))
	if e != nil {
		t.Fatal(e)
	}
	registry, e := OpenIdentityRegistry(persistence.NewIdentityFile(filepath.Join(temp, "identity.json")), time.Now)
	if e != nil {
		t.Fatal(e)
	}
	inner, e := NewProvisionedDirectoryBinder(registry, ledger, time.Now)
	if e != nil {
		t.Fatal(e)
	}
	binder := &countedStatusBinder{inner: inner}
	root := filepath.Join(temp, "server-root.der")
	if e = os.WriteFile(root, serviceCA.cert.Raw, 0600); e != nil {
		t.Fatal(e)
	}
	csr := filepath.Join(temp, "device.csr")
	certificate := filepath.Join(temp, "device.der")
	report := filepath.Join(dir, "identity-login-ui.txt")
	l, e := net.ListenTCP("tcp4", &net.TCPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if e != nil {
		t.Fatal(e)
	}
	defer l.Close()
	ctx, cancel := context.WithTimeout(context.Background(), 60*time.Second)
	defer cancel()
	l.SetDeadline(time.Now().Add(50 * time.Second))
	cmd := exec.CommandContext(ctx, probe, report, root, strconv.Itoa(l.Addr().(*net.TCPAddr).Port), csr, certificate)
	cmd.Dir = dir
	if e = cmd.Start(); e != nil {
		t.Fatal(e)
	}
	finished := make(chan error, 1)
	go func() { finished <- cmd.Wait() }()
	var public []byte
	for i := 0; i < 200; i++ {
		public, e = os.ReadFile(csr)
		if e == nil && len(public) > 0 {
			if _, e = domain.ParseEnrollmentRequest(public); e == nil {
				break
			}
		}
		time.Sleep(50 * time.Millisecond)
	}
	parsed, e := domain.ParseEnrollmentRequest(public)
	if e != nil {
		t.Fatal(e)
	}
	der, e := issuer.Issue(parsed.PublicKeyDER, time.Now())
	if e != nil {
		t.Fatal(e)
	}
	rec, e := domain.DescribeClientCertificate(der)
	if e != nil {
		t.Fatal(e)
	}
	if e = ledger.RecordIssued(rec); e != nil {
		t.Fatal(e)
	}
	staged := certificate + ".tmp"
	if e = os.WriteFile(staged, der, 0600); e != nil {
		t.Fatal(e)
	}
	if e = os.Rename(staged, certificate); e != nil {
		t.Fatal(e)
	}
	peerCSR, peerKey := testCSR(t)
	peerReq, e := domain.ParseEnrollmentRequest(peerCSR)
	if e != nil {
		t.Fatal(e)
	}
	peerDER, e := issuer.Issue(peerReq.PublicKeyDER, time.Now())
	if e != nil {
		t.Fatal(e)
	}
	peerRecord, e := domain.DescribeClientCertificate(peerDER)
	if e != nil {
		t.Fatal(e)
	}
	if e = ledger.RecordIssued(peerRecord); e != nil {
		t.Fatal(e)
	}
	serverDone := make(chan error, 4)
	go func() {
		for i := 0; i < 4; i++ {
			c, e := l.AcceptTCP()
			if e != nil {
				serverDone <- e
				return
			}
			go func() {
				serverDone <- identitytls.ServeProvisionedLoopbackStatus(ctx, c, server, clientCA.roots, binder, 5*time.Second)
			}()
		}
	}()
	peerCtx, peerCancel := context.WithCancel(ctx)
	defer peerCancel()
	peerDone := make(chan error, 1)
	var softwareApproved atomic.Bool
	go func() {
		signed, closed := 0, 0
		next := ports.DirectoryCommand{Op: "list"}
		peerDone <- identitytls.MaintainLoopbackDirectory(peerCtx, identitytls.ServiceTrustProfile{Route: "127.0.0.1", Port: l.Addr().(*net.TCPAddr).Port, ServiceName: "orbireach.test", RootDER: serviceCA.cert.Raw}, peerDER,
			func() (identitytls.StatusSigner, error) { return &statusTestSigner{peerKey, &signed, &closed}, nil },
			func() ports.DirectoryCommand { cmd := next; next = ports.DirectoryCommand{Op: "list"}; return cmd },
			func(_ identitytls.AuthenticatedStatusReceipt, response ports.DirectoryResponse) error {
				for _, p := range response.Snapshot.Proposals {
					if p.PeerFingerprint == rec.IdentityID && p.PeerApproved && !p.LocalApproved {
						next = ports.DirectoryCommand{Op: "approve", Fingerprint: rec.IdentityID, ProposalID: p.ID}
						softwareApproved.Store(true)
					}
				}
				return nil
			})
	}()
	e = <-finished
	result, re := os.ReadFile(report)
	t.Log(string(result))
	if e != nil || re != nil {
		t.Fatal(e, re)
	}
	peerCancel()
	<-peerDone
	for i := 0; i < 4; i++ {
		<-serverDone
	}
	if binder.bound.Load() != 3 || binder.closed.Load() != 3 || binder.checks.Load() < 8 || !registry.HasIdentity(rec.IdentityID) || !softwareApproved.Load() || !registry.Trusted(rec.IdentityID, peerRecord.IdentityID) {
		t.Fatal("actual pairing lifecycle mismatch", binder.bound.Load(), binder.closed.Load(), binder.checks.Load(), softwareApproved.Load())
	}
}
