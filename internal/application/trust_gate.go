package application

import "time"

// trustGate is an internal composition exercised by local application tests.
// The legacy HTTP preview uses New and does not expose these methods.
// A future trusted local adapter must verify key possession and obtain explicit
// local approval before calling bindVerifiedIdentity or approvePair. A device
// ID or possession of a temporary group credential alone is not proof.
type trustGate struct {
	registry *IdentityRegistry
	votes    map[[2]string]time.Time // directed votes, indexed by ephemeral logins
}

const pairingTTL = 90 * time.Second

func newTrustGuardedService(secret string, now func() time.Time, registry *IdentityRegistry) *Service {
	s := New(secret, now)
	// A nil or degraded registry denies access, never falls back to preview mode.
	s.trust = &trustGate{registry: registry, votes: make(map[[2]string]time.Time)}
	return s
}

func (s *Service) bindVerifiedIdentity(token, identityID string) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	d, err := s.auth(token)
	if err != nil {
		return err
	}
	if s.trust == nil || s.trust.registry == nil || !s.trust.registry.HasIdentity(identityID) {
		return ErrUnauthorized
	}
	if d.identityID != "" && d.identityID != identityID {
		return ErrConflict
	}
	for _, peer := range s.devices {
		if peer != d && peer.identityID == identityID {
			return ErrConflict
		}
	}
	d.identityID = identityID
	return nil
}

func (s *Service) bound(d *record) bool {
	return s.trust != nil && s.trust.registry != nil && d != nil &&
		d.identityID != "" && s.trust.registry.HasIdentity(d.identityID)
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

func (s *Service) clearPairVotes(a, b string) {
	delete(s.trust.votes, [2]string{a, b})
	delete(s.trust.votes, [2]string{b, a})
}

// approvePair records only a current, local approval from a verified login.
// A second independent approval is required. Votes expire and are never stored.
func (s *Service) approvePair(token, peerID string) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	actor, peer, err := s.pairParticipants(token, peerID)
	if err != nil {
		return err
	}
	a, b := actor.device.ID, peer.device.ID
	if s.canView(actor, peer) {
		s.clearPairVotes(a, b)
		return nil
	}
	if until, ok := s.trust.votes[[2]string{b, a}]; ok && s.now().Before(until) {
		s.clearPairVotes(a, b)
		err = s.trust.registry.RecordMutualApproval(actor.identityID, peer.identityID)
		s.expire()
		return err
	}
	s.trust.votes[[2]string{a, b}] = s.now().Add(pairingTTL)
	return nil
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
	for _, peer := range s.devices {
		if peer.identityID == peerIdentityID {
			s.clearPairVotes(actor.device.ID, peer.device.ID)
		}
	}
	err = s.trust.registry.Revoke(actor.identityID, peerIdentityID)
	s.expire()
	return err
}

func (s *Service) prunePairVotes() {
	if s.trust == nil {
		return
	}
	now := s.now()
	for pair, until := range s.trust.votes {
		if !now.Before(until) || !s.bound(s.devices[pair[0]]) || !s.bound(s.devices[pair[1]]) {
			delete(s.trust.votes, pair)
		}
	}
}
