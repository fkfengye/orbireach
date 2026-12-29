package application

import (
	"errors"
	"testing"
	"time"
	"universalremote/internal/domain"
)

func trustedTestService(t *testing.T) (*Service, *IdentityRegistry, *time.Time, Credentials, Credentials, Credentials) {
	t.Helper()
	now := time.Unix(1000, 0)
	clock := func() time.Time { return now }
	registry, err := OpenIdentityRegistry(&faultIdentityStore{snapshot: domain.EmptyIdentitySnapshot()}, clock)
	if err != nil {
		t.Fatal(err)
	}
	s := newTrustGuardedService(secret, clock, registry)
	clients := make([]Credentials, 3)
	for i, name := range []string{"viewer", "host", "other"} {
		key := make([]byte, 32)
		key[0] = byte(i + 1)
		identity, err := registry.RecordVerifiedDevice(key, name)
		if err != nil {
			t.Fatal(err)
		}
		clients[i], err = s.Register(secret, name, true)
		if err != nil {
			t.Fatal(err)
		}
		if err = s.bindVerifiedIdentity(clients[i].Token, identity.ID); err != nil {
			t.Fatal(err)
		}
	}
	return s, registry, &now, clients[0], clients[1], clients[2]
}

func TestTrustGateMutualApprovalAndCurrentConsent(t *testing.T) {
	s, _, _, a, b, c := trustedTestService(t)
	if _, err := s.Request(a.Token, b.Device.ID); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("unpaired request", err)
	}
	if err := s.approvePair(a.Token, b.Device.ID); err != nil {
		t.Fatal(err)
	}
	if _, err := s.Request(a.Token, b.Device.ID); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("one-sided approval", err)
	}
	if err := s.approvePair(c.Token, a.Device.ID); err != nil {
		t.Fatal(err)
	}
	if err := s.approvePair(b.Token, a.Device.ID); err != nil {
		t.Fatal(err)
	}
	ss, err := s.Request(a.Token, b.Device.ID)
	if err != nil || ss.State != domain.Requested {
		t.Fatal(ss, err)
	}
	if err = s.Signal(a.Token, ss.ID, "offer", "v=0"); !errors.Is(err, ErrConflict) {
		t.Fatal("pairing bypassed session consent", err)
	}
	if _, err = s.Decide(a.Token, ss.ID, true); !errors.Is(err, ErrNotFound) {
		t.Fatal("viewer self-authorized", err)
	}
	if _, err = s.Decide(b.Token, ss.ID, true); err != nil {
		t.Fatal(err)
	}
	if err = s.Signal(a.Token, ss.ID, "offer", "v=0"); err != nil {
		t.Fatal(err)
	}
	if err = s.revokeIdentityTrust(b.Token, s.devices[a.Device.ID].identityID); err != nil {
		t.Fatal(err)
	}
	for _, token := range []string{a.Token, b.Token} {
		p, err := s.Poll(token)
		if err != nil {
			t.Fatal(err)
		}
		if len(p.Events) != 1 || p.Events[0].Type != "closed" {
			t.Fatalf("stale events: %+v", p.Events)
		}
		if len(p.Sessions) != 1 || p.Sessions[0].State != domain.Closed {
			t.Fatal(p.Sessions)
		}
	}
	if _, err = s.Request(a.Token, b.Device.ID); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("revoked request", err)
	}
	if err = s.approvePair(a.Token, b.Device.ID); err != nil {
		t.Fatal(err)
	}
	if _, err = s.Request(a.Token, b.Device.ID); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("stale vote restored trust", err)
	}
}

func TestTrustGateRejectsMissingBindingAndExpiredVote(t *testing.T) {
	s, r, n, a, b, _ := trustedTestService(t)
	unverified, err := s.Register(secret, "unverified", true)
	if err != nil {
		t.Fatal(err)
	}
	if err = s.bindVerifiedIdentity(unverified.Token, "unknown"); !errors.Is(err, ErrUnauthorized) {
		t.Fatal(err)
	}
	if err = s.bindVerifiedIdentity(unverified.Token, s.devices[a.Device.ID].identityID); !errors.Is(err, ErrConflict) {
		t.Fatal("duplicate identity", err)
	}
	if err = s.bindVerifiedIdentity(a.Token, s.devices[b.Device.ID].identityID); !errors.Is(err, ErrConflict) {
		t.Fatal("identity rebound", err)
	}
	if err = s.approvePair(unverified.Token, b.Device.ID); !errors.Is(err, ErrUnauthorized) {
		t.Fatal(err)
	}
	if err = s.approvePair(a.Token, b.Device.ID); err != nil {
		t.Fatal(err)
	}
	for i := 0; i < 4; i++ {
		*n = n.Add(25 * time.Second)
		s.Poll(a.Token)
		s.Poll(b.Token)
	}
	if err = s.approvePair(b.Token, a.Device.ID); err != nil {
		t.Fatal(err)
	}
	if r.Trusted(s.devices[a.Device.ID].identityID, s.devices[b.Device.ID].identityID) {
		t.Fatal("expired vote used")
	}
	if err = s.approvePair(a.Token, b.Device.ID); err != nil {
		t.Fatal(err)
	}
	if err = s.Logout(a.Token); err != nil {
		t.Fatal(err)
	}
	next, err := s.Register(secret, "same name", true)
	if err != nil {
		t.Fatal(err)
	}
	if _, err = s.Request(next.Token, b.Device.ID); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("name inherited trust", err)
	}
}

func TestTrustGateFailsClosedOnStorageFailure(t *testing.T) {
	s, r, _, a, b, _ := trustedTestService(t)
	if err := s.approvePair(a.Token, b.Device.ID); err != nil {
		t.Fatal(err)
	}
	if err := s.approvePair(b.Token, a.Device.ID); err != nil {
		t.Fatal(err)
	}
	ss, err := s.Request(a.Token, b.Device.ID)
	if err != nil {
		t.Fatal(err)
	}
	if _, err = s.Decide(b.Token, ss.ID, true); err != nil {
		t.Fatal(err)
	}
	r.store.(*faultIdentityStore).fail = true
	if err = s.revokeIdentityTrust(a.Token, s.devices[b.Device.ID].identityID); !errors.Is(err, ErrIdentityStoreUnavailable) {
		t.Fatal(err)
	}
	if err = s.Signal(a.Token, ss.ID, "offer", "v=0"); !errors.Is(err, ErrConflict) {
		t.Fatal("continued after failed revoke", err)
	}
	if _, err = s.Request(a.Token, b.Device.ID); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("degraded registry authorized request", err)
	}
}

func TestTrustGateRestartPreservesPairNotSession(t *testing.T) {
	s, r, n, a, b, _ := trustedTestService(t)
	aID, bID := s.devices[a.Device.ID].identityID, s.devices[b.Device.ID].identityID
	if err := s.approvePair(a.Token, b.Device.ID); err != nil {
		t.Fatal(err)
	}
	if err := s.approvePair(b.Token, a.Device.ID); err != nil {
		t.Fatal(err)
	}
	old, err := s.Request(a.Token, b.Device.ID)
	if err != nil {
		t.Fatal(err)
	}
	if _, err = s.Decide(b.Token, old.ID, true); err != nil {
		t.Fatal(err)
	}
	clock := func() time.Time { return *n }
	r2, err := OpenIdentityRegistry(r.store, clock)
	if err != nil {
		t.Fatal(err)
	}
	next := newTrustGuardedService(secret, clock, r2)
	if _, err = next.Poll(a.Token); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("old login survived restart", err)
	}
	a2, err := next.Register(secret, "viewer", true)
	if err != nil {
		t.Fatal(err)
	}
	b2, err := next.Register(secret, "host", true)
	if err != nil {
		t.Fatal(err)
	}
	if err = next.bindVerifiedIdentity(a2.Token, aID); err != nil {
		t.Fatal(err)
	}
	if err = next.bindVerifiedIdentity(b2.Token, bID); err != nil {
		t.Fatal(err)
	}
	p, err := next.Poll(a2.Token)
	if err != nil || len(p.Sessions) != 0 {
		t.Fatal("session survived restart", p, err)
	}
	fresh, err := next.Request(a2.Token, b2.Device.ID)
	if err != nil || fresh.State != domain.Requested || fresh.ID == old.ID {
		t.Fatal(fresh, err)
	}
	if err = next.Signal(a2.Token, fresh.ID, "offer", "v=0"); !errors.Is(err, ErrConflict) {
		t.Fatal("old session approval reused", err)
	}
}
func TestTrustGateNilRegistryDoesNotFallBack(t *testing.T) {
	s := newTrustGuardedService(secret, nil, nil)
	a, err := s.Register(secret, "A", true)
	if err != nil {
		t.Fatal(err)
	}
	b, err := s.Register(secret, "B", true)
	if err != nil {
		t.Fatal(err)
	}
	if _, err = s.Request(a.Token, b.Device.ID); !errors.Is(err, ErrUnauthorized) {
		t.Fatal(err)
	}
	if p, err := s.Poll(a.Token); err != nil || len(p.Devices) != 1 || p.Devices[0].ID != a.Device.ID {
		t.Fatal(p, err)
	}
}

func TestTrustGateOfflineRevocation(t *testing.T) {
	s, _, _, a, b, _ := trustedTestService(t)
	bID := s.devices[b.Device.ID].identityID
	if err := s.approvePair(a.Token, b.Device.ID); err != nil {
		t.Fatal(err)
	}
	if err := s.approvePair(b.Token, a.Device.ID); err != nil {
		t.Fatal(err)
	}
	if err := s.Logout(b.Token); err != nil {
		t.Fatal(err)
	}
	if err := s.revokeIdentityTrust(a.Token, bID); err != nil {
		t.Fatal(err)
	}
	fresh, err := s.Register(secret, "host", true)
	if err != nil {
		t.Fatal(err)
	}
	if err = s.bindVerifiedIdentity(fresh.Token, bID); err != nil {
		t.Fatal(err)
	}
	if _, err = s.Request(a.Token, fresh.Device.ID); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("offline revoke did not prevent reconnect", err)
	}
}
