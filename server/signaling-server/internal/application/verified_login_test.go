package application

import (
	"errors"
	"testing"
	"time"
	"universalremote/internal/domain"
)

type leaseFixture struct {
	s                          *Service
	registry                   *IdentityRegistry
	n                          *time.Time
	a, b                       Credentials
	aID, bID, aHandle, bHandle string
}

func newLeaseFixture(t *testing.T, aLifetime, bLifetime time.Duration) leaseFixture {
	t.Helper()
	now := time.Unix(1000, 0)
	clock := func() time.Time { return now }
	registry, err := OpenIdentityRegistry(&faultIdentityStore{snapshot: domain.EmptyIdentitySnapshot()}, clock)
	if err != nil {
		t.Fatal(err)
	}
	s := newTrustGuardedService(secret, clock, registry)
	bind := func(name string, keyByte byte, lifetime time.Duration) (Credentials, string, string) {
		t.Helper()
		key := make([]byte, 32)
		key[0] = keyByte
		identity, e := registry.RecordVerifiedDevice(key, name)
		if e != nil {
			t.Fatal(e)
		}
		login, e := s.Register(secret, name, true)
		if e != nil {
			t.Fatal(e)
		}
		handle, e := s.bindVerifiedIdentity(login.Token, identity.ID, now.Add(lifetime))
		if e != nil {
			t.Fatal(e)
		}
		return login, identity.ID, handle
	}
	a, aID, ah := bind("A", 1, aLifetime)
	b, bID, bh := bind("B", 2, bLifetime)
	return leaseFixture{s, registry, &now, a, b, aID, bID, ah, bh}
}
func (f leaseFixture) advance(t *testing.T, delta time.Duration) {
	t.Helper()
	*f.n = f.n.Add(delta)
	for _, token := range []string{f.a.Token, f.b.Token} {
		if _, err := f.s.Poll(token); err != nil {
			t.Fatal("unexpected early expiry", err)
		}
	}
}
func TestVerifiedLeaseCertificateExpiryClosesSessionAndRejectsOldToken(t *testing.T) {
	f := newLeaseFixture(t, 40*time.Second, time.Hour)
	s, a, b := f.s, f.a, f.b
	if err := s.checkVerifiedConnection(a.Token, f.aHandle); err != nil {
		t.Fatal(err)
	}
	if err := s.checkVerifiedConnection(a.Token, f.bHandle); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("cross connection accepted", err)
	}
	proposal := beginAndApprove(t, s, a, b)
	if !proposal.Expires.Equal(f.n.Add(40 * time.Second)) {
		t.Fatal("proposal exceeded lease", proposal.Expires)
	}
	if err := s.decidePairing(b.Token, proposal.ID, true); err != nil {
		t.Fatal(err)
	}
	ss, err := s.Request(a.Token, b.Device.ID)
	if err != nil {
		t.Fatal(err)
	}
	if !ss.Expires.Equal(f.n.Add(40 * time.Second)) {
		t.Fatal("request exceeded lease", ss.Expires)
	}
	accepted, err := s.Decide(b.Token, ss.ID, true)
	if err != nil || !accepted.Expires.Equal(f.n.Add(40*time.Second)) {
		t.Fatal("approval exceeded lease", accepted, err)
	}
	f.advance(t, 20*time.Second)
	f.advance(t, 19*time.Second)
	if err = s.Signal(a.Token, ss.ID, "offer", "v=0"); err != nil {
		t.Fatal(err)
	}
	*f.n = f.n.Add(time.Second)
	if _, err = s.Poll(a.Token); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("certificate expiry did not revoke token", err)
	}
	if err = s.checkVerifiedConnection(a.Token, f.aHandle); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("expired connection accepted", err)
	}
	p, err := s.Poll(b.Token)
	if err != nil || len(p.Events) != 1 || p.Events[0].Type != "closed" || p.Events[0].Session.ID != ss.ID || p.Events[0].Session.Reason != "authentication expired" {
		t.Fatal(p, err)
	}
	if err = s.Signal(b.Token, ss.ID, "answer", "v=0"); !errors.Is(err, ErrConflict) {
		t.Fatal("old session signaling", err)
	}
	if !f.registry.Trusted(f.aID, f.bID) {
		t.Fatal("login expiry mutated approved pairing")
	}
	fresh, err := s.Register(secret, "A", true)
	if err != nil {
		t.Fatal(err)
	}
	h, err := s.bindVerifiedIdentity(fresh.Token, f.aID, f.n.Add(time.Minute))
	if err != nil || h == f.aHandle {
		t.Fatal("fresh proof", err)
	}
	s.disconnectVerifiedConnection(f.aHandle)
	if err = s.checkVerifiedConnection(fresh.Token, h); err != nil {
		t.Fatal("stale disconnect killed fresh login", err)
	}
	next, err := s.Request(fresh.Token, b.Device.ID)
	if err != nil || next.State != domain.Requested || next.ID == ss.ID {
		t.Fatal(next, err)
	}
	if err = s.Signal(fresh.Token, next.ID, "offer", "v=0"); !errors.Is(err, ErrConflict) {
		t.Fatal("old consent carried over", err)
	}
}
func TestVerifiedLeaseHardCapCannotBeExtendedByHeartbeatOrRebinding(t *testing.T) {
	f := newLeaseFixture(t, time.Hour, time.Hour)
	s := f.s
	deadline := f.n.Add(maxVerifiedLoginLifetime)
	d := s.devices[f.a.Device.ID]
	if !d.lease.deadline.Equal(deadline) {
		t.Fatal(d.lease.deadline)
	}
	if _, err := s.bindVerifiedIdentity(f.a.Token, f.aID, f.n.Add(2*time.Hour)); !errors.Is(err, ErrConflict) {
		t.Fatal("rebind renewed lease", err)
	}
	for f.n.Add(25 * time.Second).Before(deadline) {
		f.advance(t, 25*time.Second)
	}
	if !s.devices[f.a.Device.ID].lease.deadline.Equal(deadline) {
		t.Fatal("heartbeat extended lease")
	}
	*f.n = deadline
	s.Sweep()
	if _, err := s.Poll(f.a.Token); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("hard deadline not enforced", err)
	}
	if _, err := s.Poll(f.b.Token); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("hard deadline not enforced", err)
	}
	fresh, err := s.Register(secret, "new", true)
	if err != nil {
		t.Fatal(err)
	}
	for _, until := range []time.Time{time.Time{}, *f.n, f.n.Add(-time.Second)} {
		if _, err = s.bindVerifiedIdentity(fresh.Token, f.aID, until); !errors.Is(err, ErrUnauthorized) {
			t.Fatal("invalid proof lifetime", err)
		}
	}
}
func TestVerifiedConnectionDisconnectCancelsPendingApproval(t *testing.T) {
	f := newLeaseFixture(t, time.Hour, time.Hour)
	s := f.s
	p := beginAndApprove(t, s, f.a, f.b)
	s.disconnectVerifiedConnection(f.aHandle)
	if err := s.decidePairing(f.b.Token, p.ID, true); !errors.Is(err, ErrNotFound) {
		t.Fatal("disconnect preserved pending approval", err)
	}
	if f.registry.Trusted(f.aID, f.bID) {
		t.Fatal("pending pair survived disconnect")
	}
	if _, err := s.Poll(f.a.Token); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("closed transport token live", err)
	}
	// Unrelated and stale handles cannot remove another authenticated login.
	s.disconnectVerifiedConnection(f.aHandle)
	if err := s.checkVerifiedConnection(f.b.Token, f.bHandle); err != nil {
		t.Fatal(err)
	}
}
func TestVerifiedClockRollbackLatchesClosedWithoutFallback(t *testing.T) {
	f := newLeaseFixture(t, time.Hour, time.Hour)
	s := f.s
	mutuallyApprove(t, s, f.a, f.b)
	ss, err := s.Request(f.a.Token, f.b.Device.ID)
	if err != nil {
		t.Fatal(err)
	}
	if _, err = s.Decide(f.b.Token, ss.ID, true); err != nil {
		t.Fatal(err)
	}
	f.advance(t, time.Second)
	*f.n = f.n.Add(-time.Millisecond)
	if _, err = s.Poll(f.a.Token); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("rollback accepted", err)
	}
	if len(s.devices) != 0 || len(s.tokens) != 0 || s.sessions[ss.ID].State != domain.Closed {
		t.Fatal("rollback left active authorization")
	}
	*f.n = f.n.Add(time.Minute)
	if _, err = s.Register(secret, "fallback", true); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("unsafe clock reopened service", err)
	}
	if !f.registry.Trusted(f.aID, f.bID) {
		t.Fatal("clock rollback altered durable trust")
	}
}

func TestVerifiedConnectionDisconnectClosesAcceptedSession(t *testing.T) {
	f := newLeaseFixture(t, time.Hour, time.Hour)
	s := f.s
	mutuallyApprove(t, s, f.a, f.b)
	ss, err := s.Request(f.a.Token, f.b.Device.ID)
	if err != nil {
		t.Fatal(err)
	}
	if _, err = s.Decide(f.b.Token, ss.ID, true); err != nil {
		t.Fatal(err)
	}
	if err = s.Signal(f.a.Token, ss.ID, "offer", "v=0"); err != nil {
		t.Fatal(err)
	}
	s.disconnectVerifiedConnection(f.bHandle)
	p, err := s.Poll(f.a.Token)
	if err != nil || len(p.Events) != 1 || p.Events[0].Type != "closed" || p.Events[0].Session.Reason != "authenticated connection closed" {
		t.Fatal("stale events or missing terminal state", p, err)
	}
	if _, err = s.Poll(f.b.Token); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("disconnected host login survived", err)
	}
	if err = s.Signal(f.a.Token, ss.ID, "offer", "v=0"); !errors.Is(err, ErrConflict) {
		t.Fatal("closed connection allowed signaling", err)
	}
}
