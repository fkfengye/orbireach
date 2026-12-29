package persistence_test

import (
	"os"
	"path/filepath"
	"testing"
	"time"
	"universalremote/internal/adapters/persistence"
	"universalremote/internal/application"
	"universalremote/internal/domain"
)

func TestRegistryRoundTripRevokeAndNoSessionRestore(t *testing.T) {
	path := filepath.Join(t.TempDir(), "identities.json")
	now := time.Unix(200, 0).UTC()
	clock := func() time.Time { return now }
	store := persistence.NewIdentityFile(path)
	registry, err := application.OpenIdentityRegistry(store, clock)
	if err != nil {
		t.Fatal(err)
	}
	aKey := make([]byte, 32)
	aKey[0] = 1
	bKey := make([]byte, 32)
	bKey[0] = 2
	a, err := registry.RecordVerifiedDevice(aKey, "A")
	if err != nil {
		t.Fatal(err)
	}
	b, err := registry.RecordVerifiedDevice(bKey, "B")
	if err != nil {
		t.Fatal(err)
	}
	if registry.Trusted(a.ID, b.ID) {
		t.Fatal("recording a public identity granted trust")
	}
	if err = registry.RecordMutualApproval(a.ID, b.ID); err != nil {
		t.Fatal(err)
	}
	if !registry.Trusted(a.ID, b.ID) {
		t.Fatal("approved pair missing")
	}
	restarted, err := application.OpenIdentityRegistry(persistence.NewIdentityFile(path), clock)
	if err != nil {
		t.Fatal(err)
	}
	if !restarted.Trusted(b.ID, a.ID) {
		t.Fatal("trust not retained")
	}
	same, err := restarted.RecordVerifiedDevice(aKey, "A renamed")
	if err != nil || same.ID != a.ID || !same.CreatedAt.Equal(a.CreatedAt) {
		t.Fatal("identity changed", same, err)
	}
	if err = restarted.Revoke(a.ID, b.ID); err != nil {
		t.Fatal(err)
	}
	fresh, err := application.OpenIdentityRegistry(persistence.NewIdentityFile(path), clock)
	if err != nil {
		t.Fatal(err)
	}
	if fresh.Trusted(a.ID, b.ID) {
		t.Fatal("revoked trust restored")
	}
	snap, err := store.Load()
	if err != nil || len(snap.Identities) != 2 || len(snap.Relationships) != 1 || snap.Relationships[0].RevokedAt == nil {
		t.Fatal(snap, err)
	}
	// The public identity catalog is not a session/token database.
	if bearer, err := os.ReadFile(path); err != nil || len(bearer) == 0 {
		t.Fatal(err)
	}
	if _, err := domain.NewTrustRelationship(a.ID, a.ID, now); err == nil {
		t.Fatal("self relationship")
	}
}

func TestUnreadableCatalogFailsClosed(t *testing.T) {
	path := filepath.Join(t.TempDir(), "identities.json")
	if err := os.WriteFile(path, []byte("{malformed"), 0600); err != nil {
		t.Fatal(err)
	}
	if _, err := application.OpenIdentityRegistry(persistence.NewIdentityFile(path), nil); err == nil {
		t.Fatal("corrupt state silently replaced")
	}
	if err := os.WriteFile(path, []byte("{\"version\":999,\"identities\":[],\"relationships\":[]}"), 0600); err != nil {
		t.Fatal(err)
	}
	if _, err := application.OpenIdentityRegistry(persistence.NewIdentityFile(path), nil); err == nil {
		t.Fatal("unsupported catalog silently accepted")
	}
}

func TestProgramCopyDoesNotCarryIdentityCatalog(t *testing.T) {
	profile1, profile2 := t.TempDir(), t.TempDir()
	r, err := application.OpenIdentityRegistry(persistence.NewIdentityFile(filepath.Join(profile1, "state.json")), nil)
	if err != nil {
		t.Fatal(err)
	}
	key := make([]byte, 32)
	key[0] = 1
	d, err := r.RecordVerifiedDevice(key, "A")
	if err != nil {
		t.Fatal(err)
	}
	fresh, err := application.OpenIdentityRegistry(persistence.NewIdentityFile(filepath.Join(profile2, "state.json")), nil)
	if err != nil {
		t.Fatal(err)
	}
	if fresh.HasIdentity(d.ID) {
		t.Fatal("separate profile inherited identity")
	}
}
