package application

import (
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/x509"
	"errors"
	"testing"
	"time"
	"universalremote/internal/domain"
)

func legacyRegistryFixture(t *testing.T) domain.IdentitySnapshot {
	t.Helper()
	now := time.Unix(100, 0)
	s := domain.IdentitySnapshot{Version: 1}
	for i := 0; i < 2; i++ {
		key := make([]byte, 32)
		key[0] = byte(i + 1)
		d, e := domain.NewDeviceIdentity(key, "legacy", now)
		if e != nil {
			t.Fatal(e)
		}
		d.Algorithm = ""
		s.Identities = append(s.Identities, d)
	}
	pair, e := domain.NewTrustRelationship(s.Identities[0].ID, s.Identities[1].ID, now)
	if e != nil {
		t.Fatal(e)
	}
	s.Relationships = []domain.TrustRelationship{pair}
	return s
}

func TestRegistryMigrationFailureNeverReturnsUsableRegistry(t *testing.T) {
	old := legacyRegistryFixture(t)
	store := &faultIdentityStore{snapshot: old, fail: true}
	r, err := OpenIdentityRegistry(store, nil)
	if r != nil || !errors.Is(err, ErrIdentityStoreUnavailable) || store.snapshot.Version != 1 {
		t.Fatal("migration failure allowed operation", r, err)
	}
	store.fail = false
	r, err = OpenIdentityRegistry(store, nil)
	if err != nil || store.snapshot.Version != 2 {
		t.Fatal(err)
	}
	a, b := old.Identities[0], old.Identities[1]
	if !r.Trusted(a.ID, b.ID) {
		t.Fatal("legacy record lost")
	}
	if err = r.Revoke(a.ID, b.ID); err != nil {
		t.Fatal(err)
	}
	r, err = OpenIdentityRegistry(store, nil)
	if err != nil || r.Trusted(a.ID, b.ID) {
		t.Fatal("revoked relationship restored", err)
	}
}
func TestRegistryP256DoesNotInheritSameNameTrust(t *testing.T) {
	old := legacyRegistryFixture(t)
	store := &faultIdentityStore{snapshot: old}
	r, err := OpenIdentityRegistry(store, nil)
	if err != nil {
		t.Fatal(err)
	}
	k, err := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	der, err := x509.MarshalPKIXPublicKey(&k.PublicKey)
	if err != nil {
		t.Fatal(err)
	}
	p, err := r.RecordVerifiedDeviceForAlgorithm(domain.P256PublicIdentityAlgorithm, der, "legacy")
	if err != nil {
		t.Fatal(err)
	}
	if r.Trusted(p.ID, old.Identities[0].ID) || r.Trusted(p.ID, old.Identities[1].ID) {
		t.Fatal("new identity inherited old trust")
	}
	if _, err = r.RecordVerifiedDeviceForAlgorithm("unknown", der, "bad"); !errors.Is(err, ErrInvalid) {
		t.Fatal(err)
	}
	if len(store.snapshot.Identities) != 3 || len(store.snapshot.Relationships) != 1 {
		t.Fatal("unexpected persisted grants")
	}
}

func TestMigratedCatalogAloneDoesNotAuthenticateLoginOrAuthorizeView(t *testing.T) {
	old := legacyRegistryFixture(t)
	r, err := OpenIdentityRegistry(&faultIdentityStore{snapshot: old}, nil)
	if err != nil {
		t.Fatal(err)
	}
	s := newTrustGuardedService(secret, nil, r)
	a, err := s.Register(secret, "legacy", false)
	if err != nil {
		t.Fatal(err)
	}
	b, err := s.Register(secret, "legacy", true)
	if err != nil {
		t.Fatal(err)
	}
	if _, err = s.Request(a.Token, b.Device.ID); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("migrated metadata authenticated temporary login", err)
	}
	// Test-only verified identity handoff; the production adapter remains absent.
	if err = s.bindVerifiedIdentity(a.Token, old.Identities[0].ID); err != nil {
		t.Fatal(err)
	}
	if err = s.bindVerifiedIdentity(b.Token, old.Identities[1].ID); err != nil {
		t.Fatal(err)
	}
	ss, err := s.Request(a.Token, b.Device.ID)
	if err != nil || ss.State != domain.Requested {
		t.Fatal("migration granted a viewing session", ss, err)
	}
	if err = s.Signal(a.Token, ss.ID, "offer", "v=0"); !errors.Is(err, ErrConflict) {
		t.Fatal("migration bypassed current consent", err)
	}
	if _, err = s.Decide(b.Token, ss.ID, false); err != nil {
		t.Fatal(err)
	}
	if err = s.Signal(a.Token, ss.ID, "offer", "v=0"); !errors.Is(err, ErrConflict) {
		t.Fatal("declined view allowed", err)
	}
}
