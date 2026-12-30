package identitytls

import (
	"bytes"
	"context"
	"crypto"
	"crypto/tls"
	"crypto/x509"
	"errors"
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
func AuthenticateLoopbackStatus(ctx context.Context, p ServiceTrustProfile, certificateDER []byte, open OpenStatusSigner) (receipt AuthenticatedStatusReceipt, err error) {
	return runScopedStatus(ctx, p, certificateDER, open, nil, nil, nil, false)
}

// MaintainLoopbackStatus keeps a single verified connection alive until the
// caller cancels, the lease expires or a status exchange fails. Receipts only
// follow fresh authenticated replies; no reconnect or legacy fallback.
func MaintainLoopbackStatus(ctx context.Context, p ServiceTrustProfile, certificateDER []byte, open OpenStatusSigner, observe func(AuthenticatedStatusReceipt) error) error {
	if observe == nil {
		return domain.ErrInvalid
	}
	_, err := runScopedStatus(ctx, p, certificateDER, open, observe, nil, nil, false)
	return err
}

// MaintainLoopbackDirectory uses the same authenticated TLS connection and
// a single bounded directory/pairing exchange per heartbeat. No fallback.
func MaintainLoopbackDirectory(ctx context.Context, p ServiceTrustProfile, certificateDER []byte, open OpenStatusSigner, next func() ports.DirectoryCommand, observe func(AuthenticatedStatusReceipt, ports.DirectoryResponse) error) error {
	if next == nil || observe == nil {
		return domain.ErrInvalid
	}
	_, err := runScopedStatus(ctx, p, certificateDER, open, nil, next, observe, false)
	return err
}

// MaintainPrivateDirectory explicitly allows a configured RFC1918 IPv4 route
// (or loopback) with the same strict root, name and TLS 1.3 requirements.
// No public DNS resolution, discovery, proxy or legacy fallback.
func MaintainPrivateDirectory(ctx context.Context, p ServiceTrustProfile, certificateDER []byte, open OpenStatusSigner, next func() ports.DirectoryCommand, observe func(AuthenticatedStatusReceipt, ports.DirectoryResponse) error) error {
	if next == nil || observe == nil {
		return domain.ErrInvalid
	}
	_, e := runScopedStatus(ctx, p, certificateDER, open, nil, next, observe, true)
	return e
}
func runScopedStatus(ctx context.Context, p ServiceTrustProfile, certificateDER []byte, open OpenStatusSigner, observe func(AuthenticatedStatusReceipt) error, next func() ports.DirectoryCommand, directory func(AuthenticatedStatusReceipt, ports.DirectoryResponse) error, allowPrivate bool) (receipt AuthenticatedStatusReceipt, err error) {
	addr, e := netip.ParseAddr(p.Route)
	if ctx == nil || open == nil || e != nil || (!addr.IsLoopback() && !(allowPrivate && addr.Is4() && addr.IsPrivate())) || addr.Zone() != "" || p.Port < 1 || p.Port > 65535 || !validReferenceIdentity(p.ServiceName) {
		return receipt, domain.ErrInvalid
	}
	now := time.Now()
	roots, e := loadServiceRoot(p.RootDER, now)
	if e != nil {
		return receipt, e
	}
	der := append([]byte(nil), certificateDER...)
	record, e := domain.DescribeClientCertificate(der)
	if e != nil || now.Before(record.NotBefore) || !now.Before(record.NotAfter) {
		return receipt, domain.ErrUnauthorized
	}
	leaf, e := x509.ParseCertificate(der)
	if e != nil {
		return receipt, e
	}
	lifetime := 5 * time.Second
	if observe != nil || directory != nil {
		lifetime = 15 * time.Minute
	}
	ctx, cancel := context.WithTimeout(ctx, lifetime)
	defer cancel()
	handshake, stopHandshake := context.WithTimeout(ctx, 5*time.Second)
	defer stopHandshake()
	raw, e := (&net.Dialer{}).DialContext(handshake, "tcp", net.JoinHostPort(addr.String(), strconv.Itoa(p.Port)))
	if e != nil {
		return receipt, e
	}
	defer raw.Close()
	stop := context.AfterFunc(ctx, func() { raw.Close() })
	defer stop()
	deadline, _ := handshake.Deadline()
	if e = raw.SetDeadline(deadline); e != nil {
		return receipt, e
	}
	var signer StatusSigner
	defer func() {
		if signer != nil {
			if closeErr := signer.Close(); closeErr != nil {
				receipt = AuthenticatedStatusReceipt{}
				err = errors.Join(err, closeErr)
			}
		}
	}()
	serverVerified := false
	config := &tls.Config{RootCAs: roots, ServerName: p.ServiceName, MinVersion: tls.VersionTLS13, MaxVersion: tls.VersionTLS13, SessionTicketsDisabled: true}
	config.VerifyConnection = func(state tls.ConnectionState) error {
		if state.Version != tls.VersionTLS13 || state.DidResume || len(state.VerifiedChains) == 0 || len(state.PeerCertificates) == 0 || !serverAuthOnly(state.PeerCertificates[0]) {
			return domain.ErrUnauthorized
		}
		serverVerified = true
		return nil
	}
	config.GetClientCertificate = func(request *tls.CertificateRequestInfo) (*tls.Certificate, error) {
		if !serverVerified || signer != nil || request == nil || request.Version != tls.VersionTLS13 || handshake.Err() != nil {
			return nil, domain.ErrUnauthorized
		}
		candidate, openErr := open()
		if openErr != nil {
			return nil, openErr
		}
		signer = candidate
		if signer == nil {
			return nil, domain.ErrUnauthorized
		}
		public, e := x509.MarshalPKIXPublicKey(signer.Public())
		if e != nil || !bytes.Equal(public, leaf.RawSubjectPublicKeyInfo) {
			return nil, domain.ErrUnauthorized
		}
		certificate := &tls.Certificate{Certificate: [][]byte{der}, PrivateKey: signer, Leaf: leaf, SupportedSignatureAlgorithms: []tls.SignatureScheme{tls.ECDSAWithP256AndSHA256}}
		if e = request.SupportsCertificate(certificate); e != nil {
			return nil, e
		}
		return certificate, nil
	}
	secure := tls.Client(raw, config)
	if e = secure.HandshakeContext(handshake); e != nil {
		return receipt, e
	}
	state := secure.ConnectionState()
	if !state.HandshakeComplete || !serverVerified || signer == nil || state.Version != tls.VersionTLS13 || state.DidResume {
		return receipt, domain.ErrUnauthorized
	}
	// The private key handle is not needed after the authenticated handshake.
	// Retire it before sending even the narrow application status request.
	closeErr := signer.Close()
	signer = nil
	if closeErr != nil {
		return receipt, closeErr
	}
	hardUntil, _ := ctx.Deadline()
	if record.NotAfter.Before(hardUntil) {
		hardUntil = record.NotAfter
	}
	for _, chain := range state.VerifiedChains {
		for _, cert := range chain {
			if cert.NotAfter.Before(hardUntil) {
				hardUntil = cert.NotAfter
			}
		}
	}
	setExchangeDeadline := func() error {
		if e := ctx.Err(); e != nil {
			return e
		}
		now := time.Now()
		if !now.Before(hardUntil) {
			return domain.ErrUnauthorized
		}
		limit := now.Add(3 * time.Second)
		if hardUntil.Before(limit) {
			limit = hardUntil
		}
		return raw.SetDeadline(limit)
	}
	exchange := func(op, expected byte) error {
		if e := setExchangeDeadline(); e != nil {
			return e
		}
		n, e := secure.Write([]byte{op})
		if e != nil {
			return e
		}
		if n != 1 {
			return io.ErrShortWrite
		}
		var reply [1]byte
		if _, e = io.ReadFull(secure, reply[:]); e != nil {
			return e
		}
		if reply[0] != expected {
			return domain.ErrUnauthorized
		}
		return nil
	}
	if e = exchange(0x43, 0x4f); e != nil {
		return receipt, e
	}
	if e = exchange(0x51, 0x50); e != nil {
		return receipt, e
	}
	status := AuthenticatedStatusReceipt{"TLS 1.3", p.ServiceName, record.CertificateID, record.IdentityID}
	if observe != nil || directory != nil {
		ticker := time.NewTicker(time.Second)
		defer ticker.Stop()
		for {
			if e = ctx.Err(); e != nil {
				return receipt, e
			}
			if !time.Now().Before(hardUntil) {
				return receipt, domain.ErrUnauthorized
			}
			if directory != nil {
				if e = setExchangeDeadline(); e != nil {
					return receipt, e
				}
				response, dirErr := exchangeDirectory(secure, next(), record.IdentityID)
				if dirErr != nil {
					return receipt, dirErr
				}
				if e = ctx.Err(); e != nil || !time.Now().Before(hardUntil) {
					return receipt, domain.ErrUnauthorized
				}
				if e = directory(status, response); e != nil {
					return receipt, e
				}
			} else if e = observe(status); e != nil {
				return receipt, e
			}
			select {
			case <-ctx.Done():
				return receipt, ctx.Err()
			case <-ticker.C:
			}
			if e = exchange(0x51, 0x50); e != nil {
				return receipt, e
			}
		}
	}
	if e = secure.Close(); e != nil {
		return receipt, e
	}
	if e = ctx.Err(); e != nil {
		return receipt, e
	}
	return status, nil
}
