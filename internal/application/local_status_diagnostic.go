package application

import "universalremote/internal/ports"

// NewDiagnosticStatusBinder composes the disposable enrollment ledger with a
// separate public identity catalog. It exposes only status binding, never
// remote session commands or the preview registration API.
func (c *LocalEnrollmentCoordinator) NewDiagnosticStatusBinder(registry *IdentityRegistry) (ports.StatusConnectionBinder, error) {
	if c == nil || c.inner == nil || registry == nil {
		return nil, ErrUnauthorized
	}
	secret, err := RandomID(32)
	if err != nil {
		return nil, err
	}
	return newCertificateGuardedService(secret, c.inner.now, registry, c.inner), nil
}
