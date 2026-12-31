package identitytls

import (
	"context"
	"crypto"
	"crypto/x509"
	"io"
	"net"
	"net/netip"
	"strconv"
	"time"
	"universalremote/internal/domain"
	"universalremote/internal/ports"
)

// StatusSigner is opened only after the configured TLS 1.3 server has been
// authenticated on this very connection. The transport owns and closes it.
type StatusSigner interface {
	crypto.Signer
	io.Closer
}
type OpenStatusSigner func() (StatusSigner, error)

type AuthenticatedStatusReceipt struct {
	Protocol            string `json:"protocol"`
	ServiceName         string `json:"serviceName"`
	CertificateID       string `json:"certificateId"`
	IdentityFingerprint string `json:"identityFingerprint"`
}

// AuthenticateLoopbackStatus is a one-shot status-only authenticated client.
// It does not trust an earlier preflight, use a legacy token, send commands,
// start media, or connect outside loopback. TLS 1.3 validates server certificate,
// signature and Finished before sending the client's certificate/proof. There
// is deliberately no TLS 1.2 downgrade or insecure verification override.
// The signer is opened lazily by the TLS certificate-selection callback.
func AuthenticateLoopbackStatus(ctx context.Context, p ServiceTrustProfile,
	certificateDER []byte, open OpenStatusSigner) (AuthenticatedStatusReceipt, error) {
	return runScopedStatus(ctx, p, certificateDER, open, nil, nil, nil, false)
}

// MaintainLoopbackStatus keeps a single verified connection alive until the
// caller cancels, the lease expires or a status exchange fails. Receipts only
// follow fresh authenticated replies; no reconnect or legacy fallback.
func MaintainLoopbackStatus(ctx context.Context, p ServiceTrustProfile, certificateDER []byte,
	open OpenStatusSigner, observe func(AuthenticatedStatusReceipt) error) error {
	if observe == nil {
		return domain.ErrInvalid
	}
	_, err := runScopedStatus(ctx, p, certificateDER, open, observe, nil, nil, false)
	return err
}

// MaintainLoopbackDirectory uses the same authenticated TLS connection and
// a single bounded directory/pairing exchange per heartbeat. No fallback.
func MaintainLoopbackDirectory(ctx context.Context, p ServiceTrustProfile, certificateDER []byte,
	open OpenStatusSigner, next func() ports.DirectoryCommand,
	observe func(AuthenticatedStatusReceipt, ports.DirectoryResponse) error) error {
	if next == nil || observe == nil {
		return domain.ErrInvalid
	}
	_, err := runScopedStatus(ctx, p, certificateDER, open, nil, next, observe, false)
	return err
}

// MaintainPrivateDirectory explicitly allows a configured RFC1918 IPv4 route
// (or loopback) with the same strict root, name and TLS 1.3 requirements.
// No public DNS resolution, discovery, proxy or legacy fallback.
func MaintainPrivateDirectory(ctx context.Context, p ServiceTrustProfile, certificateDER []byte,
	open OpenStatusSigner, next func() ports.DirectoryCommand,
	observe func(AuthenticatedStatusReceipt, ports.DirectoryResponse) error) error {
	if next == nil || observe == nil {
		return domain.ErrInvalid
	}
	_, e := runScopedStatus(ctx, p, certificateDER, open, nil, next, observe, true)
	return e
}

type statusClientMaterial struct {
	addr   netip.Addr
	roots  *x509.CertPool
	der    []byte
	leaf   *x509.Certificate
	record domain.CertificateRecord
}

func prepareStatusClient(ctx context.Context, p ServiceTrustProfile, certificateDER []byte,
	open OpenStatusSigner, allowPrivate bool) (statusClientMaterial, error) {
	var material statusClientMaterial
	addr, err := netip.ParseAddr(p.Route)
	if ctx == nil || open == nil || err != nil || addr.Zone() != "" ||
		(!addr.IsLoopback() && !(allowPrivate && addr.Is4() && addr.IsPrivate())) ||
		p.Port < 1 || p.Port > 65535 || !validReferenceIdentity(p.ServiceName) {
		return material, domain.ErrInvalid
	}
	now := time.Now()
	roots, err := loadServiceRoot(p.RootDER, now)
	if err != nil {
		return material, err
	}
	der := append([]byte(nil), certificateDER...)
	record, err := domain.DescribeClientCertificate(der)
	if err != nil || now.Before(record.NotBefore) || !now.Before(record.NotAfter) {
		return material, domain.ErrUnauthorized
	}
	leaf, err := x509.ParseCertificate(der)
	if err != nil {
		return material, err
	}
	return statusClientMaterial{addr: addr, roots: roots, der: der, leaf: leaf, record: record}, nil
}

func runScopedStatus(ctx context.Context, p ServiceTrustProfile, certificateDER []byte, open OpenStatusSigner,
	observe func(AuthenticatedStatusReceipt) error, next func() ports.DirectoryCommand,
	directory func(AuthenticatedStatusReceipt, ports.DirectoryResponse) error, allowPrivate bool) (AuthenticatedStatusReceipt, error) {
	var receipt AuthenticatedStatusReceipt
	material, err := prepareStatusClient(ctx, p, certificateDER, open, allowPrivate)
	if err != nil {
		return receipt, err
	}
	lifetime := 5 * time.Second
	if observe != nil || directory != nil {
		lifetime = 15 * time.Minute
	}
	ctx, cancel := context.WithTimeout(ctx, lifetime)
	defer cancel()
	handshake, stopHandshake := context.WithTimeout(ctx, 5*time.Second)
	defer stopHandshake()
	raw, err := (&net.Dialer{}).DialContext(handshake, "tcp", net.JoinHostPort(material.addr.String(), strconv.Itoa(p.Port)))
	if err != nil {
		return receipt, err
	}
	defer raw.Close()
	stop := context.AfterFunc(ctx, func() { raw.Close() })
	defer stop()
	deadline, _ := handshake.Deadline()
	if err = raw.SetDeadline(deadline); err != nil {
		return receipt, err
	}
	secure, state, err := authenticateStatusConnection(handshake, raw, p.ServiceName, material, open)
	if err != nil {
		return receipt, err
	}
	hardUntil := clientStatusDeadline(ctx, material.record.NotAfter, state.VerifiedChains)
	channel := statusClientExchange{secure: secure, deadline: statusDeadline{ctx: ctx, raw: raw, hardUntil: hardUntil, idle: 3 * time.Second}}
	if err = channel.exchange(0x43, 0x4f); err != nil {
		return receipt, err
	}
	if err = channel.exchange(0x51, 0x50); err != nil {
		return receipt, err
	}
	status := AuthenticatedStatusReceipt{"TLS 1.3", p.ServiceName, material.record.CertificateID, material.record.IdentityID}
	if observe != nil || directory != nil {
		return receipt, channel.maintain(status, observe, next, directory)
	}
	if err = secure.Close(); err != nil {
		return receipt, err
	}
	if err = ctx.Err(); err != nil {
		return receipt, err
	}
	return status, nil
}

func clientStatusDeadline(ctx context.Context, expiry time.Time, chains [][]*x509.Certificate) time.Time {
	until, _ := ctx.Deadline()
	if expiry.Before(until) {
		until = expiry
	}
	for _, chain := range chains {
		for _, cert := range chain {
			if cert.NotAfter.Before(until) {
				until = cert.NotAfter
			}
		}
	}
	return until
}
