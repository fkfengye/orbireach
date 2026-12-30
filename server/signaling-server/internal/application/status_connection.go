package application

import "universalremote/internal/ports"

// BindStatusConnection is a narrow trusted-adapter boundary, not an HTTP
// endpoint. The status-only channel cannot share screens or operate sessions.
func (s *Service) BindStatusConnection(proof ports.VerifiedPeerProof) (ports.StatusConnection, error) {
	c, err := s.openCertificateConnection(proof, "Authenticated status fixture", false)
	if err != nil {
		return nil, err
	}
	return c, nil
}

func (c *certificateConnection) Check() error {
	if c == nil || c.service == nil {
		return ErrUnauthorized
	}
	s := c.service
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	_, err := s.authorize(c.actor())
	return err
}
