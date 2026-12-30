package application

import (
	"crypto/rand"
	"crypto/sha256"
	"crypto/subtle"
	"encoding/hex"
	"strings"
	"universalremote/internal/domain"
)

func RandomID(n int) (string, error) {
	b := make([]byte, n)
	if _, err := rand.Read(b); err != nil {
		return "", err
	}
	return hex.EncodeToString(b), nil
}
func (s *Service) Register(secret, name string, canShare bool) (Credentials, error) {
	hash := sha256.Sum256([]byte(secret))
	if subtle.ConstantTimeCompare(hash[:], s.ownerHash[:]) != 1 {
		return Credentials{}, ErrUnauthorized
	}
	name = strings.TrimSpace(name)
	if len(name) == 0 || len([]rune(name)) > 40 {
		return Credentials{}, ErrInvalid
	}
	id, err := RandomID(16)
	if err != nil {
		return Credentials{}, err
	}
	token, err := RandomID(32)
	if err != nil {
		return Credentials{}, err
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	if s.trust != nil && s.trust.clockUnsafe {
		return Credentials{}, ErrUnauthorized
	}
	if len(s.devices) >= maxDevices {
		return Credentials{}, ErrLimit
	}
	d := domain.Device{ID: id, Name: name, CanShare: canShare, LastSeen: s.now()}
	th := sha256.Sum256([]byte(token))
	s.devices[id] = &record{device: d, tokenHash: th}
	s.tokens[th] = id
	return Credentials{Device: d, Token: token}, nil
}
func (s *Service) auth(token string) (*record, error) {
	if len(token) != 64 {
		return nil, ErrUnauthorized
	}
	id, ok := s.tokens[sha256.Sum256([]byte(token))]
	if !ok {
		return nil, ErrUnauthorized
	}
	d := s.devices[id]
	if d == nil {
		return nil, ErrUnauthorized
	}
	now := s.now()
	if d.identityID != "" && !d.lease.valid(now) {
		s.removeDevice(id, "authentication expired")
		s.prunePairProposals()
		return nil, ErrUnauthorized
	}
	d.device.LastSeen = now
	return d, nil
}
func (s *Service) Poll(token string) (Poll, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	d, e := s.auth(token)
	if e != nil {
		return Poll{}, e
	}
	out := Poll{Devices: []domain.Device{}, Sessions: []domain.Session{}, Events: []Event{}}
	for _, p := range s.devices {
		if s.trust == nil || p == d || (s.bound(d) && s.bound(p)) {
			out.Devices = append(out.Devices, p.device)
		}
	}
	for _, ss := range s.sessions {
		if ss.Participant(d.device.ID) {
			out.Sessions = append(out.Sessions, ss)
		}
	}
	out.Events = append(out.Events, d.events...)
	d.events = nil
	return out, nil
}
func (s *Service) Logout(token string) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	d, e := s.auth(token)
	if e != nil {
		return e
	}
	s.removeDevice(d.device.ID, "logged out")
	s.prunePairProposals()
	return nil
}
