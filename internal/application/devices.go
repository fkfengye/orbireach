package application

import (
	"crypto/rand"
	"crypto/sha256"
	"crypto/subtle"
	"encoding/hex"
	"math/big"
	"strconv"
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

// Called only under the service mutex. Never recycle a locator within this
// service process. Codes are deliberately group-scoped and not secrets.
func (s *Service) allocateCode() (string, error) {
	if len(s.issuedCodes) >= 100000 {
		return "", ErrLimit
	}
	for i := 0; i < 32; i++ {
		n, e := rand.Int(rand.Reader, big.NewInt(900000000))
		if e != nil {
			return "", e
		}
		code := strconv.FormatInt(n.Int64()+100000000, 10)
		if _, exists := s.issuedCodes[code]; !exists {
			s.issuedCodes[code] = struct{}{}
			return code, nil
		}
	}
	return "", ErrConflict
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
	if s.trust != nil && (s.trust.clockUnsafe || s.trust.certificateRequired) {
		return Credentials{}, ErrUnauthorized
	}
	if len(s.devices) >= maxDevices {
		return Credentials{}, ErrLimit
	}
	if s.devices[id] != nil {
		return Credentials{}, ErrConflict
	}
	code, err := s.allocateCode()
	if err != nil {
		return Credentials{}, err
	}
	d := domain.Device{ID: id, Code: code, Name: name, CanShare: canShare, LastSeen: s.now()}
	th := sha256.Sum256([]byte(token))
	s.devices[id] = &record{device: d, tokenHash: th}
	s.tokens[th] = id
	return Credentials{Device: d, Token: token}, nil
}
func (s *Service) auth(token string) (*record, error) { return s.authorize(legacyActor(token)) }
func (s *Service) Poll(token string) (Poll, error)    { return s.pollAs(legacyActor(token)) }
func (s *Service) pollAs(actor actorRef) (Poll, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	d, e := s.authorize(actor)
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
func (s *Service) Logout(token string) error { return s.logoutAs(legacyActor(token)) }
func (s *Service) logoutAs(actor actorRef) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	d, e := s.authorize(actor)
	if e != nil {
		return e
	}
	reason := "logged out"
	if actor.handle != "" {
		reason = "authenticated connection closed"
	}
	s.removeDevice(d.device.ID, reason)
	s.prunePairProposals()
	return nil
}
