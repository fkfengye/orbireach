package application

import "universalremote/internal/domain"

func (s *Service) Request(token, target string) (domain.Session, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	viewer, e := s.auth(token)
	if e != nil {
		return domain.Session{}, e
	}
	host := s.devices[target]
	if host == nil {
		return domain.Session{}, ErrInvalid
	}
	id, e := RandomID(16)
	if e != nil {
		return domain.Session{}, e
	}
	ss, e := s.policy.Request(id, viewer.device, host.device, s.now())
	if e != nil {
		return domain.Session{}, e
	}
	if !s.canView(viewer, host) {
		return domain.Session{}, ErrUnauthorized
	}
	ss.Expires = s.limitVerifiedDeadline(ss.Expires, viewer, host)
	if !s.now().Before(ss.Expires) {
		return domain.Session{}, ErrUnauthorized
	}
	if s.busy(target) || s.busy(viewer.device.ID) {
		return domain.Session{}, ErrConflict
	}
	if !s.send(target, Event{Type: "requested", Session: ss}) {
		return domain.Session{}, ErrLimit
	}
	s.sessions[id] = ss
	return ss, nil
}
func (s *Service) Decide(token, id string, accept bool) (domain.Session, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	d, e := s.auth(token)
	if e != nil {
		return domain.Session{}, e
	}
	ss, ok := s.sessions[id]
	if !ok {
		return domain.Session{}, ErrNotFound
	}
	next, e := s.policy.Decide(ss, d.device, accept, s.now())
	if e != nil {
		return domain.Session{}, e
	}
	if next.State == domain.Closed {
		s.close(ss, next.Reason)
		return s.sessions[id], nil
	}
	ss = next
	ss.Expires = s.limitVerifiedDeadline(ss.Expires, s.devices[ss.Viewer], s.devices[ss.Host])
	if !s.now().Before(ss.Expires) {
		s.close(ss, "authentication expired")
		return domain.Session{}, ErrUnauthorized
	}
	if !s.send(ss.Viewer, Event{Type: "accepted", Session: ss}) {
		s.close(ss, "queue overflow")
		return domain.Session{}, ErrLimit
	}
	s.sessions[id] = ss
	return ss, nil
}
func (s *Service) Signal(token, id, kind, sdp string) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	d, e := s.auth(token)
	if e != nil {
		return e
	}
	ss, ok := s.sessions[id]
	if !ok {
		return ErrNotFound
	}
	if e = s.policy.Signal(ss, d.device.ID, kind, sdp, s.negotiation[id], s.now()); e != nil {
		return e
	}
	if !s.send(ss.Peer(d.device.ID), Event{Type: kind, Session: ss, SDP: sdp}) {
		s.close(ss, "queue overflow")
		return ErrLimit
	}
	s.negotiation[id] = kind
	return nil
}
func (s *Service) End(token, id string) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	d, e := s.auth(token)
	if e != nil {
		return e
	}
	ss, ok := s.sessions[id]
	if !ok || !ss.Participant(d.device.ID) {
		return ErrNotFound
	}
	if ss.State != domain.Closed {
		s.close(ss, "ended")
	}
	return nil
}
