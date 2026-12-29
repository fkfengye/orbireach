package domain

import (
	"crypto/sha256"
	"encoding/base64"
	"encoding/hex"
	"fmt"
	"strings"
	"time"
)

const LegacyIdentityCatalogVersion = 1
const IdentityCatalogVersion = 2
const Ed25519PublicIdentityAlgorithm = "Ed25519-Raw-v1"
const MaxIdentities = 128
const MaxRelationships = 1024

// DeviceIdentity is public enrollment metadata, not proof of possession.
// Only a separately authenticated enrollment adapter may call the registry.
type DeviceIdentity struct {
	ID        string    `json:"id"`
	Algorithm string    `json:"algorithm,omitempty"`
	PublicKey string    `json:"publicKey"`
	Name      string    `json:"name"`
	CreatedAt time.Time `json:"createdAt"`
}

func validPublicKey(key []byte) bool {
	if len(key) != 32 {
		return false
	}
	var any byte
	for _, v := range key {
		any |= v
	}
	return any != 0
}

// NewDeviceIdentity retains the earlier raw Ed25519 metadata constructor.
func NewDeviceIdentity(publicKey []byte, name string, now time.Time) (DeviceIdentity, error) {
	return NewDeviceIdentityForAlgorithm(Ed25519PublicIdentityAlgorithm, publicKey, name, now)
}

// NewDeviceIdentityForAlgorithm validates public metadata only. The caller
// must independently verify possession and local approval before recording it.
func NewDeviceIdentityForAlgorithm(algorithm string, publicKey []byte, name string, now time.Time) (DeviceIdentity, error) {
	name = strings.TrimSpace(name)
	if name == "" || len([]rune(name)) > 40 || now.IsZero() {
		return DeviceIdentity{}, ErrInvalid
	}
	var id string
	switch algorithm {
	case Ed25519PublicIdentityAlgorithm:
		if !validPublicKey(publicKey) {
			return DeviceIdentity{}, ErrInvalid
		}
		digest := sha256.Sum256(publicKey)
		id = hex.EncodeToString(digest[:])
	case P256PublicIdentityAlgorithm:
		var err error
		id, err = P256PublicFingerprint(publicKey)
		if err != nil {
			return DeviceIdentity{}, err
		}
	default:
		return DeviceIdentity{}, ErrInvalid
	}
	return DeviceIdentity{ID: id, Algorithm: algorithm, PublicKey: base64.RawURLEncoding.EncodeToString(publicKey), Name: name, CreatedAt: now.UTC()}, nil
}

func (d DeviceIdentity) Validate() error {
	key, e := base64.RawURLEncoding.DecodeString(d.PublicKey)
	if e != nil {
		return ErrInvalid
	}
	expected, e := NewDeviceIdentityForAlgorithm(d.Algorithm, key, d.Name, d.CreatedAt)
	if e != nil || d.ID != expected.ID || d.PublicKey != expected.PublicKey || d.Name != expected.Name {
		return ErrInvalid
	}
	return nil
}

func validIdentityID(id string) bool {
	if len(id) != 64 || strings.ToLower(id) != id {
		return false
	}
	_, e := hex.DecodeString(id)
	return e == nil
}

// A mutual trust relationship only identifies an approved peer. It never
// authorizes a screen-sharing session; current session consent remains required.
type TrustRelationship struct {
	A          string     `json:"a"`
	B          string     `json:"b"`
	ApprovedAt time.Time  `json:"approvedAt"`
	RevokedAt  *time.Time `json:"revokedAt,omitempty"`
}

func NewTrustRelationship(a, b string, now time.Time) (TrustRelationship, error) {
	if !validIdentityID(a) || !validIdentityID(b) || a == b || now.IsZero() {
		return TrustRelationship{}, ErrInvalid
	}
	if a > b {
		a, b = b, a
	}
	return TrustRelationship{A: a, B: b, ApprovedAt: now.UTC()}, nil
}
func (r TrustRelationship) Involves(id string) bool { return r.A == id || r.B == id }
func (r TrustRelationship) Active() bool            { return r.RevokedAt == nil }
func (r TrustRelationship) Revoke(now time.Time) TrustRelationship {
	if r.RevokedAt == nil {
		n := now.UTC()
		if n.Before(r.ApprovedAt) {
			n = r.ApprovedAt
		}
		r.RevokedAt = &n
	}
	return r
}
func (r TrustRelationship) Validate() error {
	if !validIdentityID(r.A) || !validIdentityID(r.B) || r.A >= r.B || r.ApprovedAt.IsZero() {
		return ErrInvalid
	}
	if r.RevokedAt != nil && (r.RevokedAt.IsZero() || r.RevokedAt.Before(r.ApprovedAt)) {
		return ErrInvalid
	}
	return nil
}

type IdentitySnapshot struct {
	Version       int                 `json:"version"`
	Identities    []DeviceIdentity    `json:"identities"`
	Relationships []TrustRelationship `json:"relationships"`
}

func EmptyIdentitySnapshot() IdentitySnapshot {
	return IdentitySnapshot{Version: IdentityCatalogVersion, Identities: []DeviceIdentity{}, Relationships: []TrustRelationship{}}
}
func (s IdentitySnapshot) Validate() error {
	if s.Version != IdentityCatalogVersion && s.Version != LegacyIdentityCatalogVersion {
		return fmt.Errorf("unsupported identity catalog version: %d", s.Version)
	}
	if len(s.Identities) > MaxIdentities || len(s.Relationships) > MaxRelationships {
		return ErrLimit
	}
	ids := map[string]bool{}
	for _, d := range s.Identities {
		if s.Version == LegacyIdentityCatalogVersion {
			if d.Algorithm != "" {
				return fmt.Errorf("V1 catalog contains algorithm field: %w", ErrInvalid)
			}
			d.Algorithm = Ed25519PublicIdentityAlgorithm
		}
		if e := d.Validate(); e != nil || ids[d.ID] {
			return fmt.Errorf("invalid or duplicate device identity: %w", ErrInvalid)
		}
		ids[d.ID] = true
	}
	pairs := map[[2]string]bool{}
	for _, r := range s.Relationships {
		key := [2]string{r.A, r.B}
		if e := r.Validate(); e != nil || !ids[r.A] || !ids[r.B] || pairs[key] {
			return fmt.Errorf("invalid or duplicate trust record: %w", ErrInvalid)
		}
		pairs[key] = true
	}
	return nil
}
func (s IdentitySnapshot) Clone() IdentitySnapshot {
	out := EmptyIdentitySnapshot()
	out.Version = s.Version
	out.Identities = append(out.Identities, s.Identities...)
	for _, r := range s.Relationships {
		if r.RevokedAt != nil {
			n := *r.RevokedAt
			r.RevokedAt = &n
		}
		out.Relationships = append(out.Relationships, r)
	}
	return out
}

// MigrateIdentitySnapshot returns an independently owned V2 snapshot. V1
// raw-key fingerprints and trust timestamps are retained exactly; no identity,
// pairing or session grant is created by migration.
func MigrateIdentitySnapshot(s IdentitySnapshot) (IdentitySnapshot, error) {
	if err := s.Validate(); err != nil {
		return IdentitySnapshot{}, err
	}
	out := s.Clone()
	if out.Version == LegacyIdentityCatalogVersion {
		out.Version = IdentityCatalogVersion
		for i := range out.Identities {
			out.Identities[i].Algorithm = Ed25519PublicIdentityAlgorithm
		}
	}
	if err := out.Validate(); err != nil {
		return IdentitySnapshot{}, err
	}
	return out, nil
}
