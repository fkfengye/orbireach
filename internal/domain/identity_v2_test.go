package domain

import (
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/x509"
	"reflect"
	"testing"
	"time"
)

func TestCatalogV2MixedAlgorithmIdentity(t *testing.T) {
	now := time.Unix(200, 0)
	raw := make([]byte, 32)
	raw[0] = 1
	ed, err := NewDeviceIdentity(raw, "same name", now)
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
	p, err := NewDeviceIdentityForAlgorithm(P256PublicIdentityAlgorithm, der, "same name", now)
	if err != nil {
		t.Fatal(err)
	}
	fp, _ := P256PublicFingerprint(der)
	if ed.Algorithm != Ed25519PublicIdentityAlgorithm || p.Algorithm != P256PublicIdentityAlgorithm || p.ID != fp || p.ID == ed.ID {
		t.Fatal("algorithm identity mismatch")
	}
	s := EmptyIdentitySnapshot()
	s.Identities = []DeviceIdentity{ed, p}
	if err = s.Validate(); err != nil {
		t.Fatal(err)
	}
	for _, mutate := range []func(*DeviceIdentity){
		func(d *DeviceIdentity) { d.Algorithm = "unknown" },
		func(d *DeviceIdentity) { d.Algorithm = "" },
		func(d *DeviceIdentity) { d.Algorithm = Ed25519PublicIdentityAlgorithm },
		func(d *DeviceIdentity) { d.ID = ed.ID },
		func(d *DeviceIdentity) { d.PublicKey = ed.PublicKey },
	} {
		bad := s.Clone()
		mutate(&bad.Identities[1])
		if bad.Validate() == nil {
			t.Fatal("invalid V2 identity accepted")
		}
	}
	if _, err = NewDeviceIdentityForAlgorithm(Ed25519PublicIdentityAlgorithm, der, "bad", now); err == nil {
		t.Fatal("DER confused with raw key")
	}
	if _, err = NewDeviceIdentityForAlgorithm(P256PublicIdentityAlgorithm, raw, "bad", now); err == nil {
		t.Fatal("raw key confused with DER")
	}
}

func TestCatalogV1MigrationPreservesRecords(t *testing.T) {
	now := time.Unix(200, 0)
	historical := IdentitySnapshot{Version: 1}
	for i := 0; i < 3; i++ {
		raw := make([]byte, 32)
		raw[0] = byte(i + 1)
		d, err := NewDeviceIdentity(raw, "legacy", now)
		if err != nil {
			t.Fatal(err)
		}
		d.Algorithm = ""
		historical.Identities = append(historical.Identities, d)
	}
	a, b, c := historical.Identities[0], historical.Identities[1], historical.Identities[2]
	active, _ := NewTrustRelationship(a.ID, b.ID, now)
	revoked, _ := NewTrustRelationship(a.ID, c.ID, now)
	historical.Relationships = []TrustRelationship{active, revoked.Revoke(now.Add(time.Second))}
	before := historical.Clone()
	migrated, err := MigrateIdentitySnapshot(historical)
	if err != nil {
		t.Fatal(err)
	}
	if migrated.Version != 2 || migrated.Validate() != nil {
		t.Fatal("invalid migrated snapshot")
	}
	if !reflect.DeepEqual(before, historical) {
		t.Fatal("migration changed original")
	}
	for i, d := range migrated.Identities {
		if d.Algorithm != Ed25519PublicIdentityAlgorithm {
			t.Fatal("missing legacy algorithm")
		}
		d.Algorithm = ""
		if d != before.Identities[i] {
			t.Fatal("legacy identity changed")
		}
	}
	if !reflect.DeepEqual(before.Relationships, migrated.Relationships) {
		t.Fatal("trust records changed")
	}
	migrated.Relationships[1].RevokedAt = nil
	if historical.Relationships[1].Active() {
		t.Fatal("migration aliases old trust")
	}
	second, err := MigrateIdentitySnapshot(migrated)
	if err != nil || !reflect.DeepEqual(second, migrated) {
		t.Fatal("migration not idempotent")
	}
	historical.Identities[0].Algorithm = Ed25519PublicIdentityAlgorithm
	if _, err = MigrateIdentitySnapshot(historical); err == nil {
		t.Fatal("mixed V1 accepted")
	}
	historical.Version = 999
	if _, err = MigrateIdentitySnapshot(historical); err == nil {
		t.Fatal("future version accepted")
	}
}
