package application

import "universalremote/internal/domain"

func (s *Service) send(id string, e Event) bool {
	d := s.devices[id]
	if d == nil || len(d.events) >= maxEvents {
		return false
	}
	d.events = append(d.events, e)
	return true
}
func (s *Service) close(sess domain.Session, reason string) {
	delete(s.negotiation, sess.ID)
	sess = s.policy.Close(sess, reason, s.now())
	s.sessions[sess.ID] = sess
	// Drop stale requests, approval and SDP before announcing terminal state.
	s.dropSessionEvents(sess.Host, sess.ID)
	s.dropSessionEvents(sess.Viewer, sess.ID)
	// Session snapshot in Poll remains authoritative even if event queue is full.
	s.send(sess.Host, Event{Type: "closed", Session: sess})
	s.send(sess.Viewer, Event{Type: "closed", Session: sess})
}
func (s *Service) expire() {
	n := s.now()
	// Secure composition latches backwards wall-clock movement. The
	// legacy preview keeps its existing behavior and is not a fallback.
	if s.trust != nil {
		wall := n.UTC()
		if wall.IsZero() || (!s.trust.lastWall.IsZero() && wall.Before(s.trust.lastWall)) {
			s.trust.clockUnsafe = true
		}
		if wall.After(s.trust.lastWall) {
			s.trust.lastWall = wall
		}
	}
	for id, d := range s.devices {
		switch {
		case s.trust != nil && s.trust.clockUnsafe:
			s.removeDevice(id, "authentication clock unsafe")
		case d.identityID != "" && s.trust != nil && s.trust.certificateRequired && !s.certificateAdmitted(d.lease.certificateID, d.identityID):
			s.removeDevice(id, "certificate revoked or unavailable")
		case d.identityID != "" && !d.lease.valid(n):
			s.removeDevice(id, "authentication expired")
		case n.Sub(d.device.LastSeen) > deviceTTL:
			s.removeDevice(id, "device offline")
		}
	}

	s.prunePairProposals()
	for id, ss := range s.sessions {
		if s.trust != nil && ss.State != domain.Closed && !s.canView(s.devices[ss.Viewer], s.devices[ss.Host]) {
			s.close(ss, "device trust revoked or unavailable")
			continue
		}
		if !n.Before(ss.Expires) {
			if ss.State == domain.Closed {
				delete(s.sessions, id)
			} else {
				s.close(ss, "expired")
			}
		}
	}
}

// Called only while holding the service lock. Removed logins lose their
// tokens and all pending approvals; peers retain a terminal session snapshot.
func (s *Service) removeDevice(id, reason string) {
	d := s.devices[id]
	if d == nil {
		return
	}
	delete(s.tokens, d.tokenHash)
	delete(s.devices, id)
	for _, ss := range s.sessions {
		if ss.State != domain.Closed && ss.Participant(id) {
			s.close(ss, reason)
		}
	}
}

func (s *Service) Sweep() { s.mu.Lock(); defer s.mu.Unlock(); s.expire() }
func (s *Service) busy(id string) bool {
	for _, ss := range s.sessions {
		if ss.State != domain.Closed && ss.Participant(id) {
			return true
		}
	}
	return false
}

// dropSessionEvents removes all unconsumed events for a completed session
// so a delayed client cannot act on old approvals or SDP after termination.
func (s *Service) dropSessionEvents(deviceID, sessionID string) {
	d := s.devices[deviceID]
	if d == nil {
		return
	}
	kept := make([]Event, 0, len(d.events))
	for _, event := range d.events {
		if event.Session.ID != sessionID {
			kept = append(kept, event)
		}
	}
	d.events = kept
}
