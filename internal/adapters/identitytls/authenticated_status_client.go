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
	addr, e := netip.ParseAddr(p.Route)
	if ctx == nil || open == nil || e != nil || !addr.IsLoopback() || addr.Zone() != "" || p.Port < 1 || p.Port > 65535 || !validReferenceIdentity(p.ServiceName) {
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
	ctx, cancel := context.WithTimeout(ctx, 5*time.Second)
	defer cancel()
	raw, e := (&net.Dialer{}).DialContext(ctx, "tcp", net.JoinHostPort(addr.String(), strconv.Itoa(p.Port)))
	if e != nil {
		return receipt, e
	}
	defer raw.Close()
	stop := context.AfterFunc(ctx, func() { raw.Close() })
	defer stop()
	deadline, _ := ctx.Deadline()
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
		if !serverVerified || signer != nil || request == nil || request.Version != tls.VersionTLS13 || ctx.Err() != nil {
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
	if e = secure.HandshakeContext(ctx); e != nil {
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
	exchange := func(op, expected byte) error {
		if e := ctx.Err(); e != nil {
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
	if e = secure.Close(); e != nil {
		return receipt, e
	}
	if e = ctx.Err(); e != nil {
		return receipt, e
	}
	return AuthenticatedStatusReceipt{"TLS 1.3", p.ServiceName, record.CertificateID, record.IdentityID}, nil
}
