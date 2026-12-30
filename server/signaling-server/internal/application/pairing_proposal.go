package application

import "time"

// Each explicit pairing request binds two current login IDs and two already
// verified stable identities. An invitation alone is NOT an approval. The ID
// is a correlation ID, not a credential. The trusted local approval adapter
// must obtain independent user decisions; no HTTP or media route exposes this.
type pairingProposal struct {
	ID, A, B, AIdentity, BIdentity string
	Expires                        time.Time
	AApproved, BApproved           bool
}

const pairingTTL = 90 * time.Second
const maxPendingPairings = 64

func (p pairingProposal) involves(a, b string) bool {
	return p.A == a && p.B == b || p.B == a && p.A == b
}
func (s *Service) currentPairing(p pairingProposal) bool {
	a, b := s.devices[p.A], s.devices[p.B]
	return s.now().Before(p.Expires) && s.bound(a) && s.bound(b) &&
		a.identityID == p.AIdentity && b.identityID == p.BIdentity
}
func (s *Service) beginPairing(token, peerID string) (pairingProposal, error) {
	return s.beginPairingAs(legacyActor(token), peerID)
}
func (s *Service) beginPairingAs(ref actorRef, peerID string) (pairingProposal, error) {
	return s.beginPairingAsExpected(ref, peerID, "")
}
func (s *Service) beginPairingAsExpected(ref actorRef, peerID, expected string) (pairingProposal, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	actor, peer, err := s.pairParticipants(ref, peerID)
	if err != nil {
		return pairingProposal{}, err
	}
	if expected != "" && peer.identityID != expected {
		return pairingProposal{}, ErrUnauthorized
	}
	if s.canView(actor, peer) {
		return pairingProposal{}, ErrConflict
	}
	for _, pending := range s.trust.proposals {
		if pending.involves(actor.device.ID, peerID) {
			return pairingProposal{}, ErrConflict
		}
	}
	if len(s.trust.proposals) >= maxPendingPairings {
		return pairingProposal{}, ErrLimit
	}
	id, err := RandomID(16)
	if err != nil {
		return pairingProposal{}, err
	}
	if _, exists := s.trust.proposals[id]; exists {
		return pairingProposal{}, ErrConflict
	}
	p := pairingProposal{ID: id, A: actor.device.ID, B: peer.device.ID, AIdentity: actor.identityID, BIdentity: peer.identityID, Expires: s.now().Add(pairingTTL)}
	p.Expires = s.limitVerifiedDeadline(p.Expires, actor, peer)
	if !s.now().Before(p.Expires) {
		return pairingProposal{}, ErrUnauthorized
	}
	s.trust.proposals[id] = p
	return p, nil
}
func (s *Service) decidePairing(token, id string, accept bool) error {
	return s.decidePairingAs(legacyActor(token), id, accept)
}
func (s *Service) decidePairingAs(ref actorRef, id string, accept bool) error {
	return s.decidePairingAsExpected(ref, id, accept, "")
}
func (s *Service) decidePairingAsExpected(ref actorRef, id string, accept bool, expected string) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	actor, err := s.authorize(ref)
	if err != nil {
		return err
	}
	if s.trust == nil {
		return ErrUnauthorized
	}
	p, ok := s.trust.proposals[id]
	if !ok || !s.currentPairing(p) || actor.device.ID != p.A && actor.device.ID != p.B {
		return ErrNotFound
	}
	if expected != "" && ((actor.device.ID == p.A && expected != p.BIdentity) || (actor.device.ID == p.B && expected != p.AIdentity)) {
		return ErrUnauthorized
	}
	if !accept {
		delete(s.trust.proposals, id)
		return nil
	}
	if s.canView(s.devices[p.A], s.devices[p.B]) {
		delete(s.trust.proposals, id)
		return ErrConflict
	}
	if actor.device.ID == p.A {
		if p.AApproved {
			return ErrConflict
		}
		p.AApproved = true
	} else {
		if p.BApproved {
			return ErrConflict
		}
		p.BApproved = true
	}
	if !p.AApproved || !p.BApproved {
		s.trust.proposals[id] = p
		return nil
	}
	// Remove before persistence: even a failed write cannot be replayed.
	delete(s.trust.proposals, id)
	err = s.trust.registry.RecordMutualApproval(p.AIdentity, p.BIdentity)
	s.expire()
	return err
}
func (s *Service) cancelPairProposals(a, b string) bool {
	canceled := false
	for id, p := range s.trust.proposals {
		if p.involves(a, b) {
			delete(s.trust.proposals, id)
			canceled = true
		}
	}
	return canceled
}
func (s *Service) prunePairProposals() {
	if s.trust == nil {
		return
	}
	for id, p := range s.trust.proposals {
		if !s.currentPairing(p) {
			delete(s.trust.proposals, id)
		}
	}
}
