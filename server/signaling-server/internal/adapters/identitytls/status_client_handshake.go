package identitytls

import (
	"bytes"
	"context"
	"crypto/tls"
	"crypto/x509"
	"errors"
	"net"
	"universalremote/internal/domain"
)

// signerOwnership 仅持有本次已核验服务握手取得的签名资源。
// 部分获取返回错误也必须回收；任何失败不进入应用层。
type signerOwnership struct {
	signer   StatusSigner
	verified bool
}

func (s *signerOwnership) close() error {
	if s.signer == nil {
		return nil
	}
	signer := s.signer
	s.signer = nil
	return signer.Close()
}

func (s *signerOwnership) verifyServer(state tls.ConnectionState) error {
	if state.Version != tls.VersionTLS13 || state.DidResume || len(state.VerifiedChains) == 0 ||
		len(state.PeerCertificates) == 0 || !serverAuthOnly(state.PeerCertificates[0]) {
		return domain.ErrUnauthorized
	}
	s.verified = true
	return nil
}

func (s *signerOwnership) selectCertificate(ctx context.Context, request *tls.CertificateRequestInfo,
	material statusClientMaterial, open OpenStatusSigner) (*tls.Certificate, error) {
	if !s.verified || s.signer != nil || request == nil || request.Version != tls.VersionTLS13 || ctx.Err() != nil {
		return nil, domain.ErrUnauthorized
	}
	candidate, err := open()
	// 即使 open 返回错误，非空句柄的生命周期仍属于本次握手。
	s.signer = candidate
	if err != nil {
		return nil, err
	}
	if s.signer == nil {
		return nil, domain.ErrUnauthorized
	}
	public, err := x509.MarshalPKIXPublicKey(s.signer.Public())
	if err != nil || !bytes.Equal(public, material.leaf.RawSubjectPublicKeyInfo) {
		return nil, domain.ErrUnauthorized
	}
	cert := &tls.Certificate{
		Certificate: [][]byte{material.der}, PrivateKey: s.signer, Leaf: material.leaf,
		SupportedSignatureAlgorithms: []tls.SignatureScheme{tls.ECDSAWithP256AndSHA256},
	}
	if err = request.SupportsCertificate(cert); err != nil {
		return nil, err
	}
	return cert, nil
}

func authenticateStatusConnection(ctx context.Context, raw net.Conn, name string,
	material statusClientMaterial, open OpenStatusSigner) (secure *tls.Conn, state tls.ConnectionState, err error) {
	owner := &signerOwnership{}
	defer func() {
		if closeErr := owner.close(); closeErr != nil {
			secure = nil
			if err == nil {
				err = closeErr
			} else {
				err = errors.Join(err, closeErr)
			}
		}
	}()
	config := &tls.Config{
		RootCAs: material.roots, ServerName: name,
		MinVersion: tls.VersionTLS13, MaxVersion: tls.VersionTLS13, SessionTicketsDisabled: true,
		VerifyConnection: owner.verifyServer,
		GetClientCertificate: func(request *tls.CertificateRequestInfo) (*tls.Certificate, error) {
			return owner.selectCertificate(ctx, request, material, open)
		},
	}
	secure = tls.Client(raw, config)
	if err = secure.HandshakeContext(ctx); err != nil {
		return nil, state, err
	}
	state = secure.ConnectionState()
	if !state.HandshakeComplete || !owner.verified || owner.signer == nil ||
		state.Version != tls.VersionTLS13 || state.DidResume {
		return nil, state, domain.ErrUnauthorized
	}
	// 私钥句柄在应用状态交换之前结束生命周期。
	return secure, state, nil
}
