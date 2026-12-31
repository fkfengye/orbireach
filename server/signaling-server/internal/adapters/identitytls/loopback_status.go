package identitytls

import (
	"context"
	"crypto/tls"
	"crypto/x509"
	"errors"
	"io"
	"net"
	"time"
	"universalremote/internal/domain"
	"universalremote/internal/ports"
)

const statusLifetime = 15 * time.Minute
const maxStatusIdle = 5 * time.Second

// ServeLoopbackStatus owns an already accepted loopback TCP connection.
// It intentionally does not create a listener or offer any new operation.
// A fixed readiness byte (C/O) and status byte (Q/P) form the status protocol.
// The explicit root pool and server key are provided by the local composition.
func ServeLoopbackStatus(ctx context.Context, raw net.Conn, server tls.Certificate,
	roots *x509.CertPool, binder ports.StatusConnectionBinder, idle time.Duration) error {
	return serveScopedStatus(ctx, raw, server, roots, binder, idle, tls.VersionTLS12, allowLoopback)
}

// Provisioned service deliberately accepts TLS 1.3 only.
func ServeProvisionedLoopbackStatus(ctx context.Context, raw net.Conn, server tls.Certificate,
	roots *x509.CertPool, binder ports.StatusConnectionBinder, idle time.Duration) error {
	return serveScopedStatus(ctx, raw, server, roots, binder, idle, tls.VersionTLS13, allowLoopback)
}

// ServeProvisionedLANStatus uses only the preconfigured existing private scope.
func ServeProvisionedLANStatus(ctx context.Context, raw net.Conn, server tls.Certificate,
	roots *x509.CertPool, binder ports.StatusConnectionBinder, idle time.Duration, scope LANScope) error {
	return serveScopedStatus(ctx, raw, server, roots, binder, idle, tls.VersionTLS13,
		func(c net.Conn) bool { return scope.Allows(c.LocalAddr(), c.RemoteAddr()) })
}

func serveScopedStatus(ctx context.Context, raw net.Conn, server tls.Certificate, roots *x509.CertPool,
	binder ports.StatusConnectionBinder, idle time.Duration, minVersion uint16, allow func(net.Conn) bool) error {
	if raw == nil {
		return domain.ErrInvalid
	}
	defer raw.Close()
	if ctx == nil || roots == nil || binder == nil || len(server.Certificate) == 0 || server.PrivateKey == nil || idle <= 0 || idle > maxStatusIdle {
		return domain.ErrInvalid
	}
	if allow == nil || !allow(raw) {
		return domain.ErrUnauthorized
	}
	if err := ctx.Err(); err != nil {
		return err
	}
	stop := context.AfterFunc(ctx, func() { raw.Close() })
	defer stop()
	started := time.Now()
	secure, proof, err := handshakeStatusServer(ctx, raw, server, roots, minVersion, started)
	if err != nil {
		return err
	}
	hardDeadline := started.Add(statusLifetime)
	if proof.ValidUntil().Before(hardDeadline) {
		hardDeadline = proof.ValidUntil()
	}
	deadline := statusDeadline{ctx: ctx, raw: raw, hardUntil: hardDeadline, idle: idle}
	lease, err := bindReadyStatus(secure, deadline, binder, proof)
	if err != nil {
		return err
	}
	defer lease.Close()
	exchange := statusServerExchange{secure: secure, deadline: deadline, lease: lease, minVersion: minVersion}
	if err = exchange.reply(0x4f); err != nil {
		return err
	}
	return exchange.serve()
}

func handshakeStatusServer(ctx context.Context, raw net.Conn, server tls.Certificate,
	roots *x509.CertPool, minVersion uint16, started time.Time) (*tls.Conn, ClientIdentity, error) {
	if err := raw.SetDeadline(started.Add(maxStatusIdle)); err != nil {
		return nil, ClientIdentity{}, err
	}
	trustedRoots := roots.Clone()
	secure := tls.Server(raw, &tls.Config{
		Certificates: []tls.Certificate{server}, ClientCAs: trustedRoots, ClientAuth: tls.RequireAndVerifyClientCert,
		MinVersion: minVersion, MaxVersion: tls.VersionTLS13, SessionTicketsDisabled: true,
	})
	if err := secure.HandshakeContext(ctx); err != nil {
		return nil, ClientIdentity{}, err
	}
	proof, err := VerifyClientState(secure.ConnectionState(), trustedRoots, time.Now())
	if err != nil {
		return nil, ClientIdentity{}, err
	}
	return secure, proof, nil
}

func bindReadyStatus(secure io.Reader, deadline statusDeadline, binder ports.StatusConnectionBinder,
	proof ports.VerifiedPeerProof) (ports.StatusConnection, error) {
	if err := deadline.set(); err != nil {
		return nil, err
	}
	var op [1]byte
	if _, err := io.ReadFull(secure, op[:]); err != nil {
		return nil, err
	}
	if op[0] != 0x43 {
		return nil, domain.ErrInvalid
	}
	if err := deadline.ctx.Err(); err != nil {
		return nil, err
	}
	lease, err := binder.BindStatusConnection(proof)
	if err != nil {
		// 部分绑定即使返回错误仍需结束该租约，不派发任何状态消息。
		if lease != nil {
			lease.Close()
		}
		return nil, err
	}
	if lease == nil {
		return nil, domain.ErrUnauthorized
	}
	return lease, nil
}

type statusServerExchange struct {
	secure     io.ReadWriter
	deadline   statusDeadline
	lease      ports.StatusConnection
	minVersion uint16
}

func (s statusServerExchange) checkReply() error {
	if err := s.deadline.set(); err != nil {
		return err
	}
	return s.lease.Check()
}

func (s statusServerExchange) reply(value byte) error {
	if err := s.checkReply(); err != nil {
		return err
	}
	return writeStatusByte(s.secure, value)
}

func (s statusServerExchange) directory() error {
	dir, ok := s.lease.(ports.DirectoryConnection)
	if s.minVersion != tls.VersionTLS13 || !ok {
		return domain.ErrUnauthorized
	}
	var command ports.DirectoryCommand
	if err := readDirectoryFrame(s.secure, &command, maxDirectoryRequest); err != nil {
		return err
	}
	if !command.Valid() {
		return domain.ErrInvalid
	}
	response, err := dir.Execute(command)
	if err != nil {
		return err
	}
	if err = s.checkReply(); err != nil {
		return err
	}
	return writeDirectoryFrame(s.secure, response, maxDirectoryResponse)
}

func (s statusServerExchange) serve() error {
	var op [1]byte
	for {
		if err := s.deadline.set(); err != nil {
			return err
		}
		if _, err := io.ReadFull(s.secure, op[:]); err != nil {
			if errors.Is(err, io.EOF) {
				return nil
			}
			return err
		}
		switch op[0] {
		case directoryOp:
			if err := s.directory(); err != nil {
				return err
			}
		case 0x51:
			if err := s.reply(0x50); err != nil {
				return err
			}
		default:
			return domain.ErrInvalid
		}
	}
}
