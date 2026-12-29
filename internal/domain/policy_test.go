package domain

import (
	"errors"
	"testing"
	"time"
)

func TestSessionPolicyBoundaries(t *testing.T) {
	now := time.Unix(100, 0)
	policy := ViewPolicy{RequestTTL: 90 * time.Second, SessionTTL: 30 * time.Minute, ClosedTTL: time.Minute}
	viewer := Device{ID: "viewer"}
	host := Device{ID: "host", CanShare: true}
	s, err := policy.Request("session", viewer, host, now)
	if err != nil || s.State != Requested || s.Scope != ViewScope || !s.Expires.Equal(now.Add(90*time.Second)) {
		t.Fatalf("request: %+v %v", s, err)
	}
	if _, err := policy.Request("self", viewer, viewer, now); !errors.Is(err, ErrInvalid) {
		t.Fatalf("self request: %v", err)
	}
	if _, err := policy.Decide(s, viewer, true, now); !errors.Is(err, ErrNotFound) {
		t.Fatalf("self approval: %v", err)
	}
	if err := policy.Signal(s, viewer.ID, "offer", "v=0", "", now); !errors.Is(err, ErrConflict) {
		t.Fatalf("pre-consent signal: %v", err)
	}
	approved, err := policy.Decide(s, host, true, now)
	if err != nil || approved.State != Accepted || !approved.Expires.Equal(now.Add(30*time.Minute)) {
		t.Fatalf("approval %+v %v", approved, err)
	}
	if _, err := policy.Decide(s, host, true, s.Expires); !errors.Is(err, ErrConflict) {
		t.Fatalf("expiry: %v", err)
	}
	if err := policy.Signal(approved, viewer.ID, "offer", "v=0", "", now); err != nil {
		t.Fatal(err)
	}
	if err := policy.Signal(approved, host.ID, "answer", "v=0", "", now); !errors.Is(err, ErrConflict) {
		t.Fatalf("answer before offer: %v", err)
	}
	if err := policy.Signal(approved, viewer.ID, "offer", "v=0", "offer", now); !errors.Is(err, ErrConflict) {
		t.Fatalf("duplicate: %v", err)
	}
	if err := policy.Signal(approved, host.ID, "answer", "v=0", "offer", now); err != nil {
		t.Fatal(err)
	}
	closed := policy.Close(approved, "revoked", now)
	if closed.State != Closed || closed.Reason != "revoked" || !closed.Expires.Equal(now.Add(time.Minute)) {
		t.Fatalf("close: %+v", closed)
	}
	if err := policy.Signal(closed, viewer.ID, "offer", "v=0", "", now); !errors.Is(err, ErrConflict) {
		t.Fatal(err)
	}
}

func TestIdentityAndTrustAreSeparateFromSessionGrant(t *testing.T) {
	now := time.Unix(200, 0)
	aKey := make([]byte, 32)
	aKey[0] = 1
	bKey := make([]byte, 32)
	bKey[0] = 2
	a, err := NewDeviceIdentity(aKey, "device A", now)
	if err != nil {
		t.Fatal(err)
	}
	same, err := NewDeviceIdentity(aKey, "renamed", now.Add(time.Hour))
	if err != nil || same.ID != a.ID {
		t.Fatal("identity changed with metadata", err)
	}
	b, err := NewDeviceIdentity(bKey, "device B", now)
	if err != nil || a.ID == b.ID {
		t.Fatal("identity collision", err)
	}
	if _, err := NewDeviceIdentity([]byte{1}, "bad", now); err == nil {
		t.Fatal("malformed key accepted")
	}
	trust, err := NewTrustRelationship(a.ID, b.ID, now)
	if err != nil || !trust.Active() || !trust.Involves(b.ID) {
		t.Fatal(trust, err)
	}
	revoked := trust.Revoke(now.Add(time.Second))
	if revoked.Active() || revoked.RevokedAt == nil {
		t.Fatal("revocation did not close trust")
	}
	if _, err := NewTrustRelationship(a.ID, a.ID, now); err == nil {
		t.Fatal("self trust accepted")
	}
}
