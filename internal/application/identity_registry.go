package application

import (
	"errors"
	"fmt"
	"sync"
	"time"
	"universalremote/internal/domain"
	"universalremote/internal/ports"
)

var ErrIdentityStoreUnavailable = errors.New("identity storage unavailable; recovery required")

// IdentityRegistry is the persistent public metadata foundation of v0.4.
// It is deliberately NOT wired to a network endpoint. The caller must
// independently verify key possession and mutual approval before recording
// them; a catalog entry is not authentication or a viewing-session grant.
type IdentityRegistry struct {
	mu       sync.Mutex
	store    ports.IdentityStore
	now      ports.Clock
	state    domain.IdentitySnapshot
	degraded bool
}

func OpenIdentityRegistry(store ports.IdentityStore, clock ports.Clock) (*IdentityRegistry, error) {
	if store == nil {
		return nil, ErrInvalid
	}
	if clock == nil {
		clock = time.Now
	}
	state, err := store.Load()
	if err != nil {
		return nil, err
	}
	next, err := domain.MigrateIdentitySnapshot(state)
	if err != nil {
		return nil, err
	}
	if state.Version != next.Version {
		if err = store.Save(next.Clone()); err != nil {
			return nil, fmt.Errorf("%w: migrate identity catalog: %v", ErrIdentityStoreUnavailable, err)
		}
	}
	return &IdentityRegistry{store: store, now: clock, state: next}, nil
}
func (r *IdentityRegistry) replace(next domain.IdentitySnapshot) error {
	if err := next.Validate(); err != nil {
		return err
	}
	if err := r.store.Save(next.Clone()); err != nil {
		r.degraded = true
		return fmt.Errorf("%w: %v", ErrIdentityStoreUnavailable, err)
	}
	r.state = next
	return nil
}
func identityIndex(s domain.IdentitySnapshot, id string) int {
	for i, d := range s.Identities {
		if d.ID == id {
			return i
		}
	}
	return -1
}
func relationshipIndex(s domain.IdentitySnapshot, a, b string) int {
	if a > b {
		a, b = b, a
	}
	for i, v := range s.Relationships {
		if v.A == a && v.B == b {
			return i
		}
	}
	return -1
}
func (r *IdentityRegistry) RecordVerifiedDevice(key []byte, name string) (domain.DeviceIdentity, error) {
	return r.RecordVerifiedDeviceForAlgorithm(domain.Ed25519PublicIdentityAlgorithm, key, name)
}

// RecordVerifiedDeviceForAlgorithm is an internal application boundary, not authentication.
// Enrollment adapters must verify key possession before calling it.
func (r *IdentityRegistry) RecordVerifiedDeviceForAlgorithm(algorithm string, key []byte, name string) (domain.DeviceIdentity, error) {
	r.mu.Lock()
	defer r.mu.Unlock()
	if r.degraded {
		return domain.DeviceIdentity{}, ErrIdentityStoreUnavailable
	}
	d, err := domain.NewDeviceIdentityForAlgorithm(algorithm, key, name, r.now())
	if err != nil {
		return domain.DeviceIdentity{}, err
	}
	n := r.state.Clone()
	if i := identityIndex(n, d.ID); i >= 0 {
		if n.Identities[i].Algorithm != d.Algorithm || n.Identities[i].PublicKey != d.PublicKey {
			return domain.DeviceIdentity{}, ErrConflict
		}
		d.CreatedAt = n.Identities[i].CreatedAt
		if n.Identities[i] == d {
			return d, nil
		}
		n.Identities[i] = d
	} else {
		n.Identities = append(n.Identities, d)
	}
	if err = r.replace(n); err != nil {
		return domain.DeviceIdentity{}, err
	}
	return d, nil
}
func (r *IdentityRegistry) HasIdentity(id string) bool {
	r.mu.Lock()
	defer r.mu.Unlock()
	return !r.degraded && identityIndex(r.state, id) >= 0
}
func (r *IdentityRegistry) RecordMutualApproval(a, b string) error {
	r.mu.Lock()
	defer r.mu.Unlock()
	if r.degraded {
		return ErrIdentityStoreUnavailable
	}
	if identityIndex(r.state, a) < 0 || identityIndex(r.state, b) < 0 {
		return ErrNotFound
	}
	trust, err := domain.NewTrustRelationship(a, b, r.now())
	if err != nil {
		return err
	}
	next := r.state.Clone()
	if i := relationshipIndex(next, a, b); i >= 0 {
		if next.Relationships[i].Active() {
			return nil
		}
		if next.Relationships[i].RevokedAt != nil && trust.ApprovedAt.Before(*next.Relationships[i].RevokedAt) {
			return ErrConflict
		}
		next.Relationships[i] = trust
	} else {
		next.Relationships = append(next.Relationships, trust)
	}
	return r.replace(next)
}
func (r *IdentityRegistry) Trusted(a, b string) bool {
	r.mu.Lock()
	defer r.mu.Unlock()
	i := relationshipIndex(r.state, a, b)
	return !r.degraded && i >= 0 && r.state.Relationships[i].Active()
}
func (r *IdentityRegistry) Revoke(a, b string) error {
	r.mu.Lock()
	defer r.mu.Unlock()
	if r.degraded {
		return ErrIdentityStoreUnavailable
	}
	next := r.state.Clone()
	i := relationshipIndex(next, a, b)
	if i < 0 {
		return ErrNotFound
	}
	if !next.Relationships[i].Active() {
		return nil
	}
	next.Relationships[i] = next.Relationships[i].Revoke(r.now())
	return r.replace(next)
}
