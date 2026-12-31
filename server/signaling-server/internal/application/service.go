package application

import (
	"crypto/sha256"
	"sync"
	"time"
	"universalremote/internal/domain"
	"universalremote/internal/ports"
)

var (
	ErrUnauthorized = domain.ErrUnauthorized
	ErrInvalid      = domain.ErrInvalid
	ErrConflict     = domain.ErrConflict
	ErrNotFound     = domain.ErrNotFound
	ErrLimit        = domain.ErrLimit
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
	device     domain.Device
	identityID string
	lease      verifiedLoginLease
	tokenHash  [32]byte
	events     []Event
}
type Service struct {
	mu          sync.Mutex
	ownerHash   [32]byte
	devices     map[string]*record
	issuedCodes map[string]struct{}
	tokens      map[[32]byte]string
	sessions    map[string]domain.Session
	negotiation map[string]string
	now         ports.Clock
	policy      domain.ViewPolicy
	trust       *trustGate
}

func New(ownerSecret string, now func() time.Time) *Service {
	if now == nil {
		now = time.Now
	}
	return &Service{
		ownerHash: sha256.Sum256([]byte(ownerSecret)), devices: map[string]*record{},
		issuedCodes: map[string]struct{}{}, tokens: map[[32]byte]string{},
		sessions: map[string]domain.Session{}, negotiation: map[string]string{}, now: now,
		policy: domain.ViewPolicy{RequestTTL: requestTTL, SessionTTL: sessionTTL, ClosedTTL: time.Minute},
	}
}
