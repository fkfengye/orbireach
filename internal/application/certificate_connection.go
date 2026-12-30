package application

import (
	"crypto/sha256"
	"crypto/subtle"
	"strings"
	"universalremote/internal/domain"
	"universalremote/internal/ports"
)

// actorRef is never decoded from a client request. The legacy preview uses a
// token; the certificate-required composition uses the exact private
// connection reference owned by its trusted transport.
type actorRef struct{ token, deviceID, handle string }

func legacyActor(token string) actorRef { return actorRef{token: token} }

// certificateConnection is held only by the trusted adapter for one live
// connection. Neither its handle nor any bearer credential is returned on the
// wire. All operations recheck the reference under the service mutex.
type certificateConnection struct {
	service *Service
	device  domain.Device
	handle  string
}

func (c *certificateConnection) actor() actorRef {
	if c == nil {
		return actorRef{}
	}
	return actorRef{deviceID: c.device.ID, handle: c.handle}
}
func (s *Service) openCertificateConnection(proof ports.VerifiedPeerProof, name string, canShare bool) (*certificateConnection, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	if s.trust == nil || !s.trust.certificateRequired || s.trust.clockUnsafe || s.trust.registry == nil || s.trust.certificateEnrollment == nil || proof == nil {
		return nil, ErrUnauthorized
	}
	name = strings.TrimSpace(name)
	if len(name) == 0 || len([]rune(name)) > 40 {
		return nil, ErrInvalid
	}
	// Consume under the same lock as admission and connection creation. Failed
	// admission cannot be retried with the same proof or upgrade a legacy token.
	evidence, e := proof.Consume()
	if e != nil {
		return nil, ErrUnauthorized
	}
	fp, e := domain.P256PublicFingerprint(evidence.PublicKeyDER)
	if e != nil || fp != evidence.Fingerprint || !domain.ValidCertificateDigest(evidence.CertificateID) {
		return nil, ErrUnauthorized
	}
	deadline, ok := s.trust.certificateEnrollment.admissionDeadline(evidence.CertificateID, fp)
	if !ok || evidence.ValidUntil.IsZero() {
		return nil, ErrUnauthorized
	}
	if evidence.ValidUntil.Before(deadline) {
		deadline = evidence.ValidUntil
	}
	for _, peer := range s.devices {
		if peer.identityID == fp {
			return nil, ErrConflict
		}
	}
	if len(s.devices) >= maxDevices {
		return nil, ErrLimit
	}
	lease, e := newVerifiedLoginLease(s.now(), deadline)
	if e != nil {
		return nil, e
	}
	id, e := RandomID(16)
	if e != nil {
		return nil, e
	}
	if s.devices[id] != nil {
		return nil, ErrConflict
	}
	identity, e := s.trust.registry.RecordVerifiedDeviceForAlgorithm(domain.P256PublicIdentityAlgorithm, evidence.PublicKeyDER, name)
	if e != nil || identity.ID != fp {
		return nil, ErrUnauthorized
	}
	if !lease.valid(s.now()) || !s.certificateAdmitted(evidence.CertificateID, fp) {
		return nil, ErrUnauthorized
	}
	lease.certificateID = evidence.CertificateID
	code, e := s.allocateCode()
	if e != nil {
		return nil, e
	}
	d := domain.Device{ID: id, Code: code, Name: name, CanShare: canShare, LastSeen: s.now()}
	s.devices[id] = &record{device: d, identityID: fp, lease: lease}
	// No token minted, no token-map entry and no legacy registration fallback.
	return &certificateConnection{service: s, device: d, handle: lease.handle}, nil
}

// The local transport should scope its entire authenticated connection
// handler here so a return/error always retires the corresponding lease.
func (s *Service) withCertificateConnection(proof ports.VerifiedPeerProof, name string, canShare bool, handler func(*certificateConnection) error) error {
	if handler == nil {
		return ErrUnauthorized
	}
	connection, e := s.openCertificateConnection(proof, name, canShare)
	if e != nil {
		return e
	}
	defer connection.Close()
	return handler(connection)
}
func (s *Service) authorize(ref actorRef) (*record, error) {
	if s.trust != nil && s.trust.certificateRequired {
		if ref.token != "" || len(ref.deviceID) != 32 || len(ref.handle) != 64 {
			return nil, ErrUnauthorized
		}
		d := s.devices[ref.deviceID]
		if !s.bound(d) || subtle.ConstantTimeCompare([]byte(d.lease.handle), []byte(ref.handle)) != 1 {
			return nil, ErrUnauthorized
		}
		now := s.now()
		if !d.lease.valid(now) {
			s.removeDevice(d.device.ID, "authentication expired")
			s.prunePairProposals()
			return nil, ErrUnauthorized
		}
		d.device.LastSeen = now
		return d, nil
	}
	if ref.deviceID != "" || ref.handle != "" || len(ref.token) != 64 {
		return nil, ErrUnauthorized
	}
	id, ok := s.tokens[sha256.Sum256([]byte(ref.token))]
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
func (c *certificateConnection) Poll() (Poll, error) {
	if c == nil || c.service == nil {
		return Poll{}, ErrUnauthorized
	}
	return c.service.pollAs(c.actor())
}
func (c *certificateConnection) Request(target string) (domain.Session, error) {
	if c == nil || c.service == nil {
		return domain.Session{}, ErrUnauthorized
	}
	return c.service.requestAs(c.actor(), target)
}
func (c *certificateConnection) Decide(id string, approve bool) (domain.Session, error) {
	if c == nil || c.service == nil {
		return domain.Session{}, ErrUnauthorized
	}
	return c.service.decideAs(c.actor(), id, approve)
}
func (c *certificateConnection) Signal(id, kind, sdp string) error {
	if c == nil || c.service == nil {
		return ErrUnauthorized
	}
	return c.service.signalAs(c.actor(), id, kind, sdp)
}
func (c *certificateConnection) End(id string) error {
	if c == nil || c.service == nil {
		return ErrUnauthorized
	}
	return c.service.endAs(c.actor(), id)
}
func (c *certificateConnection) BeginPairing(peer string) (pairingProposal, error) {
	if c == nil || c.service == nil {
		return pairingProposal{}, ErrUnauthorized
	}
	return c.service.beginPairingAs(c.actor(), peer)
}
func (c *certificateConnection) DecidePairing(id string, approve bool) error {
	if c == nil || c.service == nil {
		return ErrUnauthorized
	}
	return c.service.decidePairingAs(c.actor(), id, approve)
}
func (c *certificateConnection) RevokeTrust(peerIdentity string) error {
	if c == nil || c.service == nil {
		return ErrUnauthorized
	}
	return c.service.revokeTrustAs(c.actor(), peerIdentity)
}

// Exact transport close must retire the reference even if registry storage
// becomes unavailable. It is a local cancellation, not a remote command.
func (s *Service) closeCertificateConnection(ref actorRef) {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	if s.trust == nil || !s.trust.certificateRequired || ref.token != "" || len(ref.handle) != 64 || len(ref.deviceID) != 32 {
		return
	}
	d := s.devices[ref.deviceID]
	if d == nil || subtle.ConstantTimeCompare([]byte(d.lease.handle), []byte(ref.handle)) != 1 {
		return
	}
	s.removeDevice(d.device.ID, "authenticated connection closed")
	s.prunePairProposals()
}
func (c *certificateConnection) Close() {
	if c != nil && c.service != nil {
		c.service.closeCertificateConnection(c.actor())
	}
}
