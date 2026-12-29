package application

import (
	"errors"
	"testing"
	"time"
	"universalremote/internal/domain"
)

type faultIdentityStore struct {
	snapshot domain.IdentitySnapshot
	fail     bool
}

func (s *faultIdentityStore) Load() (domain.IdentitySnapshot, error) { return s.snapshot.Clone(), nil }
func (s *faultIdentityStore) Save(next domain.IdentitySnapshot) error {
	if s.fail {
		return errors.New("simulated storage error")
	}
	s.snapshot = next.Clone()
	return nil
}
func TestRegistrySaveFailureDoesNotGrantOrRestoreTrust(t *testing.T) {
	clock := func() time.Time { return time.Unix(200, 0) }
	store := &faultIdentityStore{snapshot: domain.EmptyIdentitySnapshot()}
	r, err := OpenIdentityRegistry(store, clock)
	if err != nil {
		t.Fatal(err)
	}
	aKey, bKey := make([]byte, 32), make([]byte, 32)
	aKey[0] = 1
	bKey[0] = 2
	a, err := r.RecordVerifiedDevice(aKey, "A")
	if err != nil {
		t.Fatal(err)
	}
	b, err := r.RecordVerifiedDevice(bKey, "B")
	if err != nil {
		t.Fatal(err)
	}
	if err = r.RecordMutualApproval(a.ID, "unknown"); !errors.Is(err, ErrNotFound) {
		t.Fatalf("unknown peer %v", err)
	}
	store.fail = true
	if err = r.RecordMutualApproval(a.ID, b.ID); err == nil || r.Trusted(a.ID, b.ID) {
		t.Fatal("failed storage save granted trust")
	}
	store.fail = false
	if err = r.RecordMutualApproval(a.ID, b.ID); !errors.Is(err, ErrIdentityStoreUnavailable) {
		t.Fatal("degraded registry did not stay closed", err)
	}
	r, err = OpenIdentityRegistry(store, clock)
	if err != nil {
		t.Fatal(err)
	}
	if err = r.RecordMutualApproval(a.ID, b.ID); err != nil {
		t.Fatal(err)
	}
	if err = r.Revoke(a.ID, b.ID); err != nil {
		t.Fatal(err)
	}
	if r.Trusted(a.ID, b.ID) {
		t.Fatal("revoke failed")
	}
	store.fail = true
	if err = r.RecordMutualApproval(a.ID, b.ID); err == nil || r.Trusted(a.ID, b.ID) {
		t.Fatal("failed reapproval restored revoked trust")
	}
	store.fail = false
	r, err = OpenIdentityRegistry(store, clock)
	if err != nil {
		t.Fatal(err)
	}
	if err = r.RecordMutualApproval(a.ID, b.ID); err != nil || !r.Trusted(a.ID, b.ID) {
		t.Fatal("explicit new approval failed", err)
	}
	store.fail = true
	if err = r.Revoke(a.ID, b.ID); !errors.Is(err, ErrIdentityStoreUnavailable) || r.Trusted(a.ID, b.ID) {
		t.Fatal("failed revocation must block in-process trust", err)
	}
}
