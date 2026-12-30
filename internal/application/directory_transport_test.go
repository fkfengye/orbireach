package application

import (
	"context"
	"crypto/ecdsa"
	"net"
	"path/filepath"
	"testing"
	"time"
	"universalremote/internal/adapters/certificateissuer"
	"universalremote/internal/adapters/identitytls"
	"universalremote/internal/adapters/persistence"
	"universalremote/internal/domain"
	"universalremote/internal/ports"
)

type directoryTestPeer struct {
	commands    chan ports.DirectoryCommand
	responses   chan ports.DirectoryResponse
	stop        context.CancelFunc
	done        chan error
	fingerprint string
}

func (d *directoryTestPeer) next(t *testing.T, test func(ports.DirectoryResponse) bool) ports.DirectoryResponse {
	t.Helper()
	timer := time.NewTimer(6 * time.Second)
	defer timer.Stop()
	for {
		select {
		case r := <-d.responses:
			if test(r) {
				return r
			}
		case e := <-d.done:
			t.Fatal("connection stopped", e)
		case <-timer.C:
			t.Fatal("directory timeout")
		}
	}
}
func TestAuthenticatedDirectoryMutualPairing(t *testing.T) {
	now := time.Now()
	ca := makeLabCA(t, now, 801)
	server := ca.issue(t, now, 802, true)
	signer, e := certificateissuer.New(ca.cert, ca.key)
	if e != nil {
		t.Fatal(e)
	}
	temp := t.TempDir()
	ledger, e := persistence.InitializeCertificateLedger(filepath.Join(temp, "ledger"))
	if e != nil {
		t.Fatal(e)
	}
	registry, e := OpenIdentityRegistry(persistence.NewIdentityFile(filepath.Join(temp, "identity.json")), time.Now)
	if e != nil {
		t.Fatal(e)
	}
	binder, e := NewProvisionedDirectoryBinder(registry, ledger, time.Now)
	if e != nil {
		t.Fatal(e)
	}
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	l, e := net.ListenTCP("tcp4", &net.TCPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if e != nil {
		t.Fatal(e)
	}
	defer l.Close()
	go func() {
		for {
			c, e := l.AcceptTCP()
			if e != nil {
				return
			}
			go identitytls.ServeProvisionedLoopbackStatus(ctx, c, server, ca.roots, binder, 5*time.Second)
		}
	}()
	start := func() *directoryTestPeer {
		t.Helper()
		csr, key := testCSR(t)
		req, e := domain.ParseEnrollmentRequest(csr)
		if e != nil {
			t.Fatal(e)
		}
		der, e := signer.Issue(req.PublicKeyDER, time.Now())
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
		child, stop := context.WithCancel(ctx)
		peer := &directoryTestPeer{make(chan ports.DirectoryCommand, 4), make(chan ports.DirectoryResponse, 20), stop, make(chan error, 1), rec.IdentityID}
		go func(k *ecdsa.PrivateKey) {
			var signed, closed int
			peer.done <- identitytls.MaintainLoopbackDirectory(child, identitytls.ServiceTrustProfile{Route: "127.0.0.1", Port: l.Addr().(*net.TCPAddr).Port, ServiceName: "orbireach.test", RootDER: ca.cert.Raw}, der,
				func() (identitytls.StatusSigner, error) { return &statusTestSigner{k, &signed, &closed}, nil },
				func() ports.DirectoryCommand {
					select {
					case cmd := <-peer.commands:
						return cmd
					default:
						return ports.DirectoryCommand{Op: "list"}
					}
				},
				func(_ identitytls.AuthenticatedStatusReceipt, r ports.DirectoryResponse) error {
					select {
					case peer.responses <- r:
						return nil
					case <-child.Done():
						return child.Err()
					}
				})
		}(key)
		return peer
	}
	a, b, c := start(), start(), start()
	defer a.stop()
	defer b.stop()
	defer c.stop()
	all := func(r ports.DirectoryResponse) bool { return len(r.Snapshot.Peers) == 2 }
	ar := a.next(t, all)
	b.next(t, all)
	c.next(t, all)
	var target ports.DirectoryPeer
	for _, p := range ar.Snapshot.Peers {
		if p.Fingerprint == b.fingerprint {
			target = p
		}
	}
	if target.DeviceID == "" {
		t.Fatal("missing peer")
	}
	a.commands <- ports.DirectoryCommand{Op: "begin", PeerID: target.DeviceID, Fingerprint: c.fingerprint}
	a.next(t, func(r ports.DirectoryResponse) bool { return r.Result == "rejected" })
	a.commands <- ports.DirectoryCommand{Op: "begin", PeerID: target.DeviceID, Fingerprint: b.fingerprint}
	pending := a.next(t, func(r ports.DirectoryResponse) bool { return len(r.Snapshot.Proposals) == 1 }).Snapshot.Proposals[0]
	b.next(t, func(r ports.DirectoryResponse) bool { return len(r.Snapshot.Proposals) == 1 })
	cr := c.next(t, all)
	if len(cr.Snapshot.Proposals) != 0 {
		t.Fatal("unrelated device saw invitation")
	}
	c.commands <- ports.DirectoryCommand{Op: "approve", ProposalID: pending.ID, Fingerprint: a.fingerprint}
	c.next(t, func(r ports.DirectoryResponse) bool { return r.Result == "rejected" })
	a.commands <- ports.DirectoryCommand{Op: "approve", ProposalID: pending.ID, Fingerprint: c.fingerprint}
	a.next(t, func(r ports.DirectoryResponse) bool { return r.Result == "rejected" && r.Operation == "approve" })
	a.commands <- ports.DirectoryCommand{Op: "approve", ProposalID: pending.ID, Fingerprint: b.fingerprint}
	a.next(t, func(r ports.DirectoryResponse) bool {
		return len(r.Snapshot.Proposals) == 1 && r.Snapshot.Proposals[0].LocalApproved
	})
	if registry.Trusted(a.fingerprint, b.fingerprint) {
		t.Fatal("single approval established trust")
	}
	b.commands <- ports.DirectoryCommand{Op: "approve", ProposalID: pending.ID, Fingerprint: a.fingerprint}
	a.next(t, func(r ports.DirectoryResponse) bool {
		for _, p := range r.Snapshot.Peers {
			if p.Fingerprint == b.fingerprint && p.Paired {
				return true
			}
		}
		return false
	})
	if !registry.Trusted(a.fingerprint, b.fingerprint) {
		t.Fatal("mutual trust not persisted")
	}
	// Pairing is not a screen grant; the host enables incoming requests
	// and independently accepts each exact view session.
	viewCmd := ports.DirectoryCommand{Op: "view-request", PeerID: target.DeviceID, Fingerprint: b.fingerprint}
	a.commands <- viewCmd
	a.next(t, func(r ports.DirectoryResponse) bool {
		return r.Operation == "view-request" && r.Result == "rejected" && r.Snapshot.View == nil
	})
	b.commands <- ports.DirectoryCommand{Op: "view-ready"}
	b.next(t, func(r ports.DirectoryResponse) bool { return r.Snapshot.ReceiveEnabled })
	a.commands <- viewCmd
	requested := a.next(t, func(r ports.DirectoryResponse) bool {
		return r.Snapshot.View != nil && r.Snapshot.View.State == domain.Requested
	}).Snapshot.View
	b.next(t, func(r ports.DirectoryResponse) bool {
		return r.Snapshot.View != nil && r.Snapshot.View.ID == requested.ID
	})
	a.commands <- ports.DirectoryCommand{Op: "view-accept", SessionID: requested.ID}
	a.next(t, func(r ports.DirectoryResponse) bool { return r.Operation == "view-accept" && r.Result == "rejected" })
	c.commands <- ports.DirectoryCommand{Op: "view-accept", SessionID: requested.ID}
	c.next(t, func(r ports.DirectoryResponse) bool {
		return r.Operation == "view-accept" && r.Result == "rejected" && r.Snapshot.View == nil
	})
	a.commands <- ports.DirectoryCommand{Op: "view-signal", SessionID: requested.ID, SignalKind: "offer", SDP: "v=0\r\n"}
	a.next(t, func(r ports.DirectoryResponse) bool { return r.Operation == "view-signal" && r.Result == "rejected" })
	b.commands <- ports.DirectoryCommand{Op: "view-accept", SessionID: requested.ID}
	a.next(t, func(r ports.DirectoryResponse) bool {
		return r.Snapshot.View != nil && r.Snapshot.View.State == domain.Accepted
	})
	a.commands <- ports.DirectoryCommand{Op: "view-signal", SessionID: requested.ID, SignalKind: "offer", SDP: "v=0\r\n"}
	b.next(t, func(r ports.DirectoryResponse) bool {
		return r.Snapshot.Signal != nil && r.Snapshot.Signal.Kind == "offer"
	})
	b.commands <- ports.DirectoryCommand{Op: "view-signal", SessionID: requested.ID, SignalKind: "answer", SDP: "v=0\r\n"}
	a.next(t, func(r ports.DirectoryResponse) bool {
		return r.Snapshot.Signal != nil && r.Snapshot.Signal.Kind == "answer"
	})
	b.commands <- ports.DirectoryCommand{Op: "view-end", SessionID: requested.ID}
	a.next(t, func(r ports.DirectoryResponse) bool { return r.Snapshot.View == nil })
	a.commands <- viewCmd
	a.next(t, func(r ports.DirectoryResponse) bool {
		return r.Snapshot.View != nil && r.Snapshot.View.State == domain.Requested
	})
	a.commands <- ports.DirectoryCommand{Op: "revoke", Fingerprint: b.fingerprint}
	a.next(t, func(r ports.DirectoryResponse) bool {
		for _, p := range r.Snapshot.Peers {
			if p.Fingerprint == b.fingerprint && !p.Paired {
				return true
			}
		}
		return false
	})
	if registry.Trusted(a.fingerprint, b.fingerprint) {
		t.Fatal("revocation failed")
	}
	a.commands <- ports.DirectoryCommand{Op: "begin", PeerID: target.DeviceID, Fingerprint: b.fingerprint}
	pending = a.next(t, func(r ports.DirectoryResponse) bool { return len(r.Snapshot.Proposals) == 1 }).Snapshot.Proposals[0]
	b.stop()
	a.next(t, func(r ports.DirectoryResponse) bool {
		return len(r.Snapshot.Peers) == 1 && len(r.Snapshot.Proposals) == 0
	})
	a.commands <- ports.DirectoryCommand{Op: "approve", ProposalID: pending.ID, Fingerprint: b.fingerprint}
	a.next(t, func(r ports.DirectoryResponse) bool { return r.Result == "rejected" })
	reopened, e := OpenIdentityRegistry(persistence.NewIdentityFile(filepath.Join(temp, "identity.json")), time.Now)
	if e != nil || reopened.Trusted(a.fingerprint, b.fingerprint) {
		t.Fatal("revocation lost after restart", e)
	}
}
