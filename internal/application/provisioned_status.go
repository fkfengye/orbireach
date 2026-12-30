package application

import (
	"universalremote/internal/domain"
	"universalremote/internal/ports"
)

// Runtime admission can read public certificate metadata, but cannot issue or
// revoke it. Offline administration holds the deployment writer lock.
type admissionOnlyLedger struct {
	lookup interface {
		Lookup(string) (domain.CertificateRecord, bool, error)
	}
}

func (r admissionOnlyLedger) Lookup(id string) (domain.CertificateRecord, bool, error) {
	return r.lookup.Lookup(id)
}
func (r admissionOnlyLedger) RecordIssued(domain.CertificateRecord) error { return ErrUnauthorized }
func (r admissionOnlyLedger) Revoke(string) error                         { return ErrUnauthorized }

type statusOnlyLease struct{ lease ports.StatusConnection }

func (l statusOnlyLease) Check() error { return l.lease.Check() }
func (l statusOnlyLease) Close()       { l.lease.Close() }

type statusOnlyBinder struct{ svc *Service }

func (b statusOnlyBinder) BindStatusConnection(p ports.VerifiedPeerProof) (ports.StatusConnection, error) {
	lease, err := b.svc.BindStatusConnection(p)
	if err != nil {
		return nil, err
	}
	return statusOnlyLease{lease}, nil
}

func newProvisionedCertificateService(registry *IdentityRegistry, ledger ports.CertificateLedger, clock ports.Clock) (*Service, error) {
	if registry == nil || ledger == nil {
		return nil, ErrUnauthorized
	}
	secret, e := RandomID(32)
	if e != nil {
		return nil, e
	}
	enrollment := newCertificateEnrollment(nil, admissionOnlyLedger{ledger}, clock)
	return newCertificateGuardedService(secret, clock, registry, enrollment), nil
}
func NewProvisionedStatusBinder(registry *IdentityRegistry, ledger ports.CertificateLedger, clock ports.Clock) (ports.StatusConnectionBinder, error) {
	svc, e := newProvisionedCertificateService(registry, ledger, clock)
	if e != nil {
		return nil, e
	}
	return statusOnlyBinder{svc}, nil
}
