package persistence_test

import (
	"bytes"
	"encoding/json"
	"os"
	"path/filepath"
	"reflect"
	"strings"
	"testing"
	"time"
	"universalremote/internal/adapters/persistence"
	"universalremote/internal/application"
	"universalremote/internal/domain"
)

func legacyFileFixture(t *testing.T) (string, domain.IdentitySnapshot, []byte) {
	t.Helper()
	path := filepath.Join(t.TempDir(), "identities.json")
	n := time.Unix(100, 0)
	old := domain.IdentitySnapshot{Version: 1}
	for i := 0; i < 3; i++ {
		key := make([]byte, 32)
		key[0] = byte(i + 1)
		d, e := domain.NewDeviceIdentity(key, "legacy", n)
		if e != nil {
			t.Fatal(e)
		}
		d.Algorithm = ""
		old.Identities = append(old.Identities, d)
	}
	a, b, c := old.Identities[0].ID, old.Identities[1].ID, old.Identities[2].ID
	active, _ := domain.NewTrustRelationship(a, b, n)
	revoked, _ := domain.NewTrustRelationship(a, c, n)
	old.Relationships = []domain.TrustRelationship{active, revoked.Revoke(n.Add(time.Second))}
	raw, e := json.MarshalIndent(old, "", "  ")
	if e != nil {
		t.Fatal(e)
	}
	raw = append(raw, '\n')
	if e = os.WriteFile(path, raw, 0600); e != nil {
		t.Fatal(e)
	}
	return path, old, raw
}

func TestFileMigrationKeepsOriginalAndPreventsLegacyRollback(t *testing.T) {
	path, old, raw := legacyFileFixture(t)
	store := persistence.NewIdentityFile(path)
	r, e := application.OpenIdentityRegistry(store, nil)
	if e != nil {
		t.Fatal(e)
	}
	backup, e := os.ReadFile(path + ".v1-backup")
	if e != nil || !bytes.Equal(backup, raw) {
		t.Fatal("original bytes not preserved", e)
	}
	migrated, e := store.Load()
	if e != nil || migrated.Version != 2 || !reflect.DeepEqual(migrated.Relationships, old.Relationships) {
		t.Fatal("invalid migration", e)
	}
	a, b, c := old.Identities[0].ID, old.Identities[1].ID, old.Identities[2].ID
	if !r.Trusted(a, b) || r.Trusted(a, c) {
		t.Fatal("trust state changed")
	}
	if e = r.Revoke(a, b); e != nil {
		t.Fatal(e)
	}
	r, e = application.OpenIdentityRegistry(store, nil)
	if e != nil || r.Trusted(a, b) {
		t.Fatal("revoked trust restored", e)
	}
	// Simulated accidental restore of an old backup, only in the disposable test.
	if e = os.WriteFile(path, raw, 0600); e != nil {
		t.Fatal(e)
	}
	if r, e = application.OpenIdentityRegistry(store, nil); e == nil || r != nil {
		t.Fatal("legacy rollback revived trust", e)
	}
	if e = os.Remove(path); e != nil {
		t.Fatal(e)
	}
	if r, e = application.OpenIdentityRegistry(store, nil); e == nil || r != nil {
		t.Fatal("missing primary fell back to backup", e)
	}
}
func TestMigrationRefusesExistingBackupAndChangedCandidate(t *testing.T) {
	path, old, raw := legacyFileFixture(t)
	store := persistence.NewIdentityFile(path)
	next, e := domain.MigrateIdentitySnapshot(old)
	if e != nil {
		t.Fatal(e)
	}
	next.Relationships = nil
	if e = store.Save(next); e == nil {
		t.Fatal("migration silently dropped records")
	}
	actual, _ := os.ReadFile(path)
	if !bytes.Equal(actual, raw) {
		t.Fatal("old catalog changed")
	}
	if e = os.WriteFile(path+".v1-backup", []byte("previous attempt"), 0600); e != nil {
		t.Fatal(e)
	}
	if r, e := application.OpenIdentityRegistry(store, nil); e == nil || r != nil {
		t.Fatal("interrupted migration should fail closed")
	}
	actual, _ = os.ReadFile(path)
	if !bytes.Equal(actual, raw) {
		t.Fatal("old catalog changed after failed migration")
	}
}
func TestCatalogJSONRejectsAmbiguousOrMixedSchema(t *testing.T) {
	path, _, raw := legacyFileFixture(t)
	legacy := string(raw)
	cases := map[string]string{
		"duplicate version":      strings.Replace(legacy, "\"version\": 1", "\"version\": 1, \"version\": 1", 1),
		"case alias":             strings.Replace(legacy, "\"version\": 1", "\"Version\": 1", 1),
		"duplicate nested id":    strings.Replace(legacy, "\"id\":", "\"id\": \"bad\", \"id\":", 1),
		"legacy algorithm field": strings.Replace(legacy, "\"publicKey\":", "\"algorithm\": \"\", \"publicKey\":", 1),
		"missing collection":     "{\"version\":1,\"identities\":[]}",
		"null collection":        "{\"version\":1,\"identities\":null,\"relationships\":[]}",
		"future version":         strings.Replace(legacy, "\"version\": 1", "\"version\": 999", 1),
	}
	for name, value := range cases {
		t.Run(name, func(t *testing.T) {
			if e := os.WriteFile(path, []byte(value), 0600); e != nil {
				t.Fatal(e)
			}
			if _, e := persistence.NewIdentityFile(path).Load(); e == nil {
				t.Fatal("ambiguous catalog accepted")
			}
			actual, _ := os.ReadFile(path)
			if string(actual) != value {
				t.Fatal("invalid input modified")
			}
		})
	}
}

func TestV2SaveRefusesDowngradeAndCorruptPrimary(t *testing.T) {
	path, old, _ := legacyFileFixture(t)
	store := persistence.NewIdentityFile(path)
	if _, err := application.OpenIdentityRegistry(store, nil); err != nil {
		t.Fatal(err)
	}
	raw, err := os.ReadFile(path)
	if err != nil {
		t.Fatal(err)
	}
	if err = store.Save(old); err == nil {
		t.Fatal("downgrade accepted")
	}
	after, _ := os.ReadFile(path)
	if !bytes.Equal(raw, after) {
		t.Fatal("downgrade modified file")
	}
	invalid := bytes.Replace(raw, []byte("\"revokedAt\": \""), []byte("\"revokedAt\": null, \"ignored\": \""), 1)
	if bytes.Equal(raw, invalid) {
		t.Fatal("fixture contains no revocation")
	}
	if err = os.WriteFile(path, invalid, 0600); err != nil {
		t.Fatal(err)
	}
	if _, err = store.Load(); err == nil {
		t.Fatal("invalid revocation accepted")
	}
	next, err := domain.MigrateIdentitySnapshot(old)
	if err != nil {
		t.Fatal(err)
	}
	if err = store.Save(next); err == nil {
		t.Fatal("corrupt primary overwritten")
	}
	after, _ = os.ReadFile(path)
	if !bytes.Equal(after, invalid) {
		t.Fatal("corrupt input modified")
	}
}
func TestV2NullRevocationAndMissingAlgorithmRejected(t *testing.T) {
	path, old, _ := legacyFileFixture(t)
	store := persistence.NewIdentityFile(path)
	if _, err := application.OpenIdentityRegistry(store, nil); err != nil {
		t.Fatal(err)
	}
	next, err := domain.MigrateIdentitySnapshot(old)
	if err != nil {
		t.Fatal(err)
	}
	raw, err := json.Marshal(next)
	if err != nil {
		t.Fatal(err)
	}
	missing := bytes.Replace(raw, []byte("\"algorithm\":\"Ed25519-Raw-v1\","), nil, 1)
	if bytes.Equal(raw, missing) {
		t.Fatal("fixture missing algorithm")
	}
	if err = os.WriteFile(path, missing, 0600); err != nil {
		t.Fatal(err)
	}
	if _, err = store.Load(); err == nil {
		t.Fatal("V2 missing algorithm accepted")
	}
	var obj map[string]json.RawMessage
	if err = json.Unmarshal(raw, &obj); err != nil {
		t.Fatal(err)
	}
	var pairs []map[string]json.RawMessage
	if err = json.Unmarshal(obj["relationships"], &pairs); err != nil {
		t.Fatal(err)
	}
	pairs[1]["revokedAt"] = json.RawMessage("null")
	obj["relationships"], err = json.Marshal(pairs)
	if err != nil {
		t.Fatal(err)
	}
	invalid, err := json.Marshal(obj)
	if err != nil {
		t.Fatal(err)
	}
	if err = os.WriteFile(path, invalid, 0600); err != nil {
		t.Fatal(err)
	}
	if _, err = store.Load(); err == nil {
		t.Fatal("explicit null silently restored revoked trust")
	}
}

// This is a V2 catalog round trip for a disposable CNG-generated public key.
// It never connects to a device or records a pair/session grant.
func TestWindowsCNGCatalogV2Interop(t *testing.T) {
	path, expected := os.Getenv("ORBIREACH_TEST_PUBLIC_DER"), os.Getenv("ORBIREACH_TEST_FINGERPRINT")
	if path == "" || expected == "" {
		t.Skip("no disposable Windows test fixture")
	}
	der, err := os.ReadFile(path)
	if err != nil {
		t.Fatal(err)
	}
	catalog := filepath.Join(t.TempDir(), "identities.json")
	store := persistence.NewIdentityFile(catalog)
	r, err := application.OpenIdentityRegistry(store, nil)
	if err != nil {
		t.Fatal(err)
	}
	d, err := r.RecordVerifiedDeviceForAlgorithm(domain.P256PublicIdentityAlgorithm, der, "temporary CNG test")
	if err != nil || d.ID != expected {
		t.Fatal("CNG public fingerprint did not match", err)
	}
	reopened, err := application.OpenIdentityRegistry(store, nil)
	if err != nil || !reopened.HasIdentity(d.ID) {
		t.Fatal("CNG public metadata not restored", err)
	}
	snapshot, err := store.Load()
	if err != nil || snapshot.Version != 2 || len(snapshot.Identities) != 1 || snapshot.Identities[0].Algorithm != domain.P256PublicIdentityAlgorithm || len(snapshot.Relationships) != 0 {
		t.Fatal("invalid V2 round trip or unexpected grant", err)
	}
}
