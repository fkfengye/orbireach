package application

import (
	"crypto/rand"
	"crypto/sha256"
	"crypto/subtle"
	"encoding/hex"
	"errors"
	"strings"
	"sync"
	"time"
	"universalremote/internal/domain"
)

var (
	ErrUnauthorized = errors.New("unauthorized")
	ErrInvalid      = errors.New("invalid request")
	ErrConflict     = errors.New("device busy or session state conflict")
	ErrNotFound     = errors.New("not found")
	ErrLimit        = errors.New("limit reached")
)

const (
	deviceTTL  = 35 * time.Second
	requestTTL = 90 * time.Second
	sessionTTL = 30 * time.Minute
	maxDevices = 24
	maxEvents  = 64
)

type Event struct {
	Type    string         `json:"type"`
	Session domain.Session `json:"session"`
	SDP     string         `json:"sdp,omitempty"`
}
type Credentials struct {
	Device domain.Device `json:"device"`
	Token  string        `json:"token"`
}
type Poll struct {
	Devices  []domain.Device  `json:"devices"`
	Sessions []domain.Session `json:"sessions"`
	Events   []Event          `json:"events"`
}
type record struct {
	device    domain.Device
	tokenHash [32]byte
	events    []Event
}
type Service struct {
	mu          sync.Mutex
	ownerHash   [32]byte
	devices     map[string]*record
	tokens      map[[32]byte]string
	sessions    map[string]domain.Session
	negotiation map[string]string
	now         func() time.Time
}

func New(ownerSecret string, now func() time.Time) *Service {
	if now == nil {
		now = time.Now
	}
	return &Service{ownerHash: sha256.Sum256([]byte(ownerSecret)), devices: map[string]*record{}, tokens: map[[32]byte]string{}, sessions: map[string]domain.Session{}, negotiation: map[string]string{}, now: now}
}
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
	d.device.LastSeen = s.now()
	return d, nil
}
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
	sess.State = domain.Closed
	sess.Reason = reason
	sess.Expires = s.now().Add(time.Minute)
	s.sessions[sess.ID] = sess
	// Session snapshot in Poll remains authoritative even if event queue is full.
	s.send(sess.Host, Event{Type: "closed", Session: sess})
	s.send(sess.Viewer, Event{Type: "closed", Session: sess})
}
func (s *Service) expire() {
	n := s.now()
	for id, d := range s.devices {
		if n.Sub(d.device.LastSeen) > deviceTTL {
			delete(s.tokens, d.tokenHash)
			delete(s.devices, id)
			for _, ss := range s.sessions {
				if ss.State != domain.Closed && ss.Participant(id) {
					s.close(ss, "device offline")
				}
			}
		}
	}
	for id, ss := range s.sessions {
		if !n.Before(ss.Expires) {
			if ss.State == domain.Closed {
				delete(s.sessions, id)
			} else {
				s.close(ss, "expired")
			}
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
func (s *Service) Request(token, target string) (domain.Session, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	viewer, e := s.auth(token)
	if e != nil {
		return domain.Session{}, e
	}
	host := s.devices[target]
	if host == nil || !host.device.CanShare || target == viewer.device.ID {
		return domain.Session{}, ErrInvalid
	}
	if s.busy(target) || s.busy(viewer.device.ID) {
		return domain.Session{}, ErrConflict
	}
	id, e := RandomID(16)
	if e != nil {
		return domain.Session{}, e
	}
	ss := domain.Session{ID: id, Host: target, Viewer: viewer.device.ID, State: domain.Requested, Expires: s.now().Add(requestTTL), Scope: "view"}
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
	if !ok || ss.Host != d.device.ID {
		return domain.Session{}, ErrNotFound
	}
	if ss.State != domain.Requested {
		return domain.Session{}, ErrConflict
	}
	if !accept {
		s.close(ss, "declined")
		return s.sessions[id], nil
	}
	if !d.device.CanShare {
		return domain.Session{}, ErrInvalid
	}
	ss.State = domain.Accepted
	ss.Expires = s.now().Add(sessionTTL)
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
	if !ok || !ss.Participant(d.device.ID) {
		return ErrNotFound
	}
	if ss.State != domain.Accepted {
		return ErrConflict
	}
	if len(sdp) < 3 || len(sdp) > 60000 || !strings.HasPrefix(sdp, "v=0") {
		return ErrInvalid
	}
	if kind == "offer" && d.device.ID != ss.Viewer || kind == "answer" && d.device.ID != ss.Host || kind != "offer" && kind != "answer" {
		return ErrInvalid
	}
	if (kind == "offer" && s.negotiation[id] != "") || (kind == "answer" && s.negotiation[id] != "offer") {
		return ErrConflict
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
		out.Devices = append(out.Devices, p.device)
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
	id := d.device.ID
	delete(s.tokens, d.tokenHash)
	delete(s.devices, id)
	for _, ss := range s.sessions {
		if ss.State != domain.Closed && ss.Participant(id) {
			s.close(ss, "logged out")
		}
	}
	return nil
}
