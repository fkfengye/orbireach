package application

import (
	"crypto/sha256"
	"time"
)

// A verified login is a short-lived, in-memory grant tied to an independently
// authenticated transport. The heartbeat cannot extend it, and it is never
// persisted with device metadata. This is not a production network adapter.
const maxVerifiedLoginLifetime = 15 * time.Minute

type verifiedLoginLease struct {
	handle            string
	certificateID     string
	started, deadline time.Time
}

func newVerifiedLoginLease(now, certUntil time.Time) (verifiedLoginLease, error) {
	now = now.UTC()
	certUntil = certUntil.UTC()
	if now.IsZero() || !now.Before(certUntil) {
		return verifiedLoginLease{}, ErrUnauthorized
	}
	deadline := now.Add(maxVerifiedLoginLifetime)
	if certUntil.Before(deadline) {
		deadline = certUntil
	}
	handle, err := RandomID(32)
	if err != nil {
		return verifiedLoginLease{}, err
	}
	return verifiedLoginLease{handle: handle, started: now, deadline: deadline}, nil
}
func (l verifiedLoginLease) valid(now time.Time) bool {
	now = now.UTC()
	return l.handle != "" && !now.Before(l.started) && now.Before(l.deadline)
}

// The transport owns the opaque connection handle. This check is a boundary
// for a future adapter, not an exposed route or replacement for user consent.
func (s *Service) checkVerifiedConnection(token, handle string) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	if len(token) != 64 || len(handle) != 64 || s.trust == nil || s.trust.clockUnsafe {
		return ErrUnauthorized
	}
	id := s.tokens[sha256.Sum256([]byte(token))]
	d := s.devices[id]
	if !s.bound(d) || d.lease.handle != handle {
		return ErrUnauthorized
	}
	return nil
}

// A close notification from the trusted transport retires only its exact
// connection, not a newly authenticated connection for the same stable ID.
// Repeated or stale disconnects are harmless.
func (s *Service) disconnectVerifiedConnection(handle string) {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	if s.trust == nil || len(handle) != 64 {
		return
	}
	for id, d := range s.devices {
		if d.lease.handle == handle {
			s.removeDevice(id, "authenticated connection closed")
			s.prunePairProposals()
			return
		}
	}
}

// Session/proposal deadlines never outlive either participant's verified
// authentication. Legacy preview deadlines continue to use the domain policy.
func (s *Service) limitVerifiedDeadline(deadline time.Time, a, b *record) time.Time {
	if s.trust == nil {
		return deadline
	}
	for _, d := range []*record{a, b} {
		if d == nil || !d.lease.valid(s.now()) {
			return time.Time{}
		}
		if d.lease.deadline.Before(deadline) {
			deadline = d.lease.deadline
		}
	}
	return deadline
}
