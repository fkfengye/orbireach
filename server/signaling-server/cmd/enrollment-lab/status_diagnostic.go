package main

import (
	"bufio"
	"context"
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/tls"
	"crypto/x509"
	"crypto/x509/pkix"
	"encoding/json"
	"errors"
	"io"
	"math/big"
	"net"
	"os"
	"path/filepath"
	"time"
	"universalremote/internal/adapters/identitytls"
	"universalremote/internal/adapters/persistence"
	"universalremote/internal/application"
	"universalremote/internal/domain"
	"universalremote/internal/ports"
)

type statusChallenge struct {
	Type                string `json:"type"`
	Port                int    `json:"port"`
	Certificate         []byte `json:"certificate"`
	ServerRoot          []byte `json:"serverRoot"`
	RequestDigest       string `json:"requestDigest"`
	IdentityFingerprint string `json:"identityFingerprint"`
}
type statusReceipt struct {
	Type                string `json:"type"`
	IdentityFingerprint string `json:"identityFingerprint"`
	Closed              bool   `json:"closed"`
}
type diagnosticBinder struct {
	inner  ports.StatusConnectionBinder
	lease  ports.StatusConnection
	checks int
}
type diagnosticLease struct {
	owner *diagnosticBinder
	ports.StatusConnection
}

func (l *diagnosticLease) Check() error {
	if err := l.StatusConnection.Check(); err != nil {
		return err
	}
	l.owner.checks++
	return nil
}
func (b *diagnosticBinder) BindStatusConnection(proof ports.VerifiedPeerProof) (ports.StatusConnection, error) {
	if b.lease != nil {
		return nil, domain.ErrConflict
	}
	lease, err := b.inner.BindStatusConnection(proof)
	if err != nil {
		return nil, err
	}
	b.lease = lease
	return &diagnosticLease{b, lease}, nil
}
func createStatusServer(now time.Time) (tls.Certificate, []byte, error) {
	deny := func(e error) (tls.Certificate, []byte, error) { return tls.Certificate{}, nil, e }
	caKey, e := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if e != nil {
		return deny(e)
	}
	serial, e := rand.Int(rand.Reader, new(big.Int).Lsh(big.NewInt(1), 128))
	if e != nil || serial.Sign() == 0 {
		return deny(domain.ErrInvalid)
	}
	ca := &x509.Certificate{
		SerialNumber: serial, Subject: pkix.Name{CommonName: "OrbiReach disposable status service CA"},
		NotBefore: now.Add(-time.Minute), NotAfter: now.Add(3 * time.Minute),
		IsCA: true, BasicConstraintsValid: true, KeyUsage: x509.KeyUsageCertSign, MaxPathLenZero: true,
	}
	rootDER, e := x509.CreateCertificate(rand.Reader, ca, ca, &caKey.PublicKey, caKey)
	if e != nil {
		return deny(e)
	}
	root, e := x509.ParseCertificate(rootDER)
	if e != nil {
		return deny(e)
	}
	key, e := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if e != nil {
		return deny(e)
	}
	serial, e = rand.Int(rand.Reader, new(big.Int).Lsh(big.NewInt(1), 128))
	if e != nil || serial.Sign() == 0 {
		return deny(domain.ErrInvalid)
	}
	leaf := &x509.Certificate{
		SerialNumber: serial, Subject: pkix.Name{CommonName: "orbireach-status.test"},
		DNSNames: []string{"orbireach-status.test"}, NotBefore: now.Add(-time.Minute), NotAfter: now.Add(2 * time.Minute),
		KeyUsage: x509.KeyUsageDigitalSignature, ExtKeyUsage: []x509.ExtKeyUsage{x509.ExtKeyUsageServerAuth},
		BasicConstraintsValid: true,
	}
	der, e := x509.CreateCertificate(rand.Reader, leaf, root, &key.PublicKey, caKey)
	if e != nil {
		return deny(e)
	}
	return tls.Certificate{Certificate: [][]byte{der}, PrivateKey: key}, rootDER, nil
}

// The dedicated UI action supplies a newly generated disposable CSR through
// an owned stdin pipe. This is never a production enrollment or login API.
// Only the public challenge leaves the ephemeral process, via stdout.
func runStatusDiagnostic(in io.Reader, out io.Writer) error {
	scan := bufio.NewScanner(in)
	scan.Buffer(make([]byte, 4096), 16384)
	var begin beginMessage
	if e := readMessage(scan, &begin); e != nil || begin.Type != "status-diagnostic" || len(begin.CSR) == 0 || len(begin.CSR) > 4096 {
		return domain.ErrInvalid
	}
	if scan.Scan() || scan.Err() != nil {
		return domain.ErrInvalid
	}
	req, err := domain.ParseEnrollmentRequest(begin.CSR)
	if err != nil {
		return err
	}
	tmp, err := os.MkdirTemp("", "orbireach-status-diagnostic-")
	if err != nil {
		return err
	}
	defer os.RemoveAll(tmp)
	ledger, err := persistence.InitializeCertificateLedger(filepath.Join(tmp, "ledger"))
	if err != nil {
		return err
	}
	ca, signer, err := createLab(time.Now())
	if err != nil {
		return err
	}
	coordinator := application.NewLocalEnrollmentCoordinator(signer, ledger, time.Now)
	proposal, err := coordinator.Begin(begin.CSR)
	if err != nil {
		return err
	}
	// Consent covers this isolated one-shot test only; the native UI does not
	// use the application's real identity or trust store.
	der, err := coordinator.Decide(proposal, true)
	if err != nil {
		return err
	}
	registry, err := application.OpenIdentityRegistry(persistence.NewIdentityFile(filepath.Join(tmp, "identity.json")), time.Now)
	if err != nil {
		return err
	}
	binder, err := coordinator.NewDiagnosticStatusBinder(registry)
	if err != nil {
		return err
	}
	observed := &diagnosticBinder{inner: binder}
	server, serverRoot, err := createStatusServer(time.Now())
	if err != nil {
		return err
	}
	roots := x509.NewCertPool()
	roots.AddCert(ca)
	// One accepted connection; never binds a LAN/WAN interface.
	listener, err := net.ListenTCP("tcp4", &net.TCPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if err != nil {
		return err
	}
	defer listener.Close()
	if err = listener.SetDeadline(time.Now().Add(5 * time.Second)); err != nil {
		return err
	}
	encoder := json.NewEncoder(out)
	if err = encoder.Encode(statusChallenge{
		"status-challenge", listener.Addr().(*net.TCPAddr).Port, der, serverRoot, proposal.RequestDigest, req.Fingerprint,
	}); err != nil {
		return err
	}
	conn, err := listener.AcceptTCP()
	if err != nil {
		return err
	}
	listener.Close()
	ctx, cancel := context.WithTimeout(context.Background(), 10*time.Second)
	defer cancel()
	if err = identitytls.ServeLoopbackStatus(ctx, conn, server, roots, observed, 5*time.Second); err != nil {
		return err
	}
	// No receipt unless the real connection checked readiness and status,
	// then returned, freeing the exact lease. A bare handshake cannot pass.
	if observed.lease == nil || observed.checks != 2 || !errors.Is(observed.lease.Check(), domain.ErrUnauthorized) {
		return domain.ErrUnauthorized
	}
	return encoder.Encode(statusReceipt{"status-complete", req.Fingerprint, true})
}
