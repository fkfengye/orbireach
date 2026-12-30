package application

import "time"

// trustGate is an internal composition exercised by local application tests.
// The legacy HTTP preview uses New and does not expose these methods.
// A future trusted local adapter must verify key possession and obtain explicit
// local approval before calling bindVerifiedIdentity or decidePairing. A device
// ID or possession of a temporary group credential alone is not proof.
type trustGate struct {
	registry    *IdentityRegistry
	proposals   map[string]pairingProposal
	lastWall    time.Time
	clockUnsafe bool
}

func newTrustGuardedService(secret string, now func() time.Time, registry *IdentityRegistry) *Service {
	s := New(secret, now)
	// A nil or degraded registry denies access, never falls back to preview mode.
	s.trust = &trustGate{registry: registry, proposals: make(map[string]pairingProposal)}
	return s
}

// Only the trusted transport may bind a fresh proof to a temporary login.
// The opaque returned handle belongs to that connection, never to a client
// request. Rebinding cannot renew a lease; a fresh proof needs a new login.
func (s *Service) bindVerifiedIdentity(token, identityID string, certificateUntil time.Time) (string, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	d, err := s.auth(token)
	if err != nil {
		return "", err
	}
	if s.trust == nil || s.trust.clockUnsafe || s.trust.registry == nil || !s.trust.registry.HasIdentity(identityID) {
		return "", ErrUnauthorized
	}
	if d.identityID != "" {
		return "", ErrConflict
	}
	for _, peer := range s.devices {
		if peer != d && peer.identityID == identityID {
			return "", ErrConflict
		}
	}
	lease, err := newVerifiedLoginLease(s.now(), certificateUntil)
	if err != nil {
		return "", err
	}
	d.identityID = identityID
	d.lease = lease
	return lease.handle, nil
}

func (s *Service) bound(d *record) bool {
	return s.trust != nil && s.trust.registry != nil && d != nil &&
		!s.trust.clockUnsafe && d.identityID != "" && d.lease.valid(s.now()) && s.trust.registry.HasIdentity(d.identityID)
}

func (s *Service) canView(viewer, host *record) bool {
	if s.trust == nil {
		return viewer != nil && host != nil
	}
	return s.bound(viewer) && s.bound(host) && s.trust.registry.Trusted(viewer.identityID, host.identityID)
}

func (s *Service) pairParticipants(token, peerID string) (*record, *record, error) {
	actor, err := s.auth(token)
	if err != nil {
		return nil, nil, err
	}
	peer := s.devices[peerID]
	if !s.bound(actor) || !s.bound(peer) {
		return nil, nil, ErrUnauthorized
	}
	if actor == peer {
		return nil, nil, ErrInvalid
	}
	return actor, peer, nil
}

// revokeIdentityTrust addresses a stable verified identity so the local user
// can remove even an offline peer. Reconcile grants even if persistence fails;
// a failed durable revoke still requires storage remediation.
func (s *Service) revokeIdentityTrust(token, peerIdentityID string) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	actor, err := s.auth(token)
	if err != nil {
		return err
	}
	if !s.bound(actor) {
		return ErrUnauthorized
	}
	if peerIdentityID == actor.identityID {
		return ErrInvalid
	}
	if !s.trust.registry.HasIdentity(peerIdentityID) {
		return ErrNotFound
	}
	canceled := false
	for _, peer := range s.devices {
		if peer.identityID == peerIdentityID {
			canceled = s.cancelPairProposals(actor.device.ID, peer.device.ID) || canceled
		}
	}
	err = s.trust.registry.Revoke(actor.identityID, peerIdentityID)
	if canceled && err == ErrNotFound {
		return nil
	}
	s.expire()
	return err
}
