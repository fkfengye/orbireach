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
// It intentionally does not create a listener or offer any media, discovery,
// pairing, session controls, arbitrary requests, device data, or credentials.
// A fixed readiness byte (C/O) and status byte (Q/P) form the entire protocol.
// The explicit root pool and server key are provided by the local composition.
// TLS state is converted to a single proof only after successful handshake and
// client readiness. Cancellation closes the underlying socket, even mid-read.
func ServeLoopbackStatus(ctx context.Context, raw net.Conn, server tls.Certificate, roots *x509.CertPool, binder ports.StatusConnectionBinder, idle time.Duration) error {
	return serveScopedStatus(ctx, raw, server, roots, binder, idle, tls.VersionTLS12, allowLoopback)
}

// Provisioned service deliberately accepts TLS 1.3 only.
func ServeProvisionedLoopbackStatus(ctx context.Context, raw net.Conn, server tls.Certificate, roots *x509.CertPool, binder ports.StatusConnectionBinder, idle time.Duration) error {
	return serveScopedStatus(ctx, raw, server, roots, binder, idle, tls.VersionTLS13, allowLoopback)
}

// ServeProvisionedLANStatus accepts only the preconfigured private interface
// and source range, then performs exactly the existing authenticated protocol.
func ServeProvisionedLANStatus(ctx context.Context, raw net.Conn, server tls.Certificate, roots *x509.CertPool, binder ports.StatusConnectionBinder, idle time.Duration, scope LANScope) error {
	return serveScopedStatus(ctx, raw, server, roots, binder, idle, tls.VersionTLS13, func(c net.Conn) bool { return scope.Allows(c.LocalAddr(), c.RemoteAddr()) })
}
func serveScopedStatus(ctx context.Context, raw net.Conn, server tls.Certificate, roots *x509.CertPool, binder ports.StatusConnectionBinder, idle time.Duration, minVersion uint16, allow func(net.Conn) bool) error {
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
	hardDeadline := started.Add(statusLifetime)
	if err := raw.SetDeadline(started.Add(maxStatusIdle)); err != nil {
		return err
	}
	trustedRoots := roots.Clone()
	secure := tls.Server(raw, &tls.Config{
		Certificates:           []tls.Certificate{server},
		ClientCAs:              trustedRoots,
		ClientAuth:             tls.RequireAndVerifyClientCert,
		MinVersion:             minVersion,
		MaxVersion:             tls.VersionTLS13,
		SessionTicketsDisabled: true,
	})
	if err := secure.HandshakeContext(ctx); err != nil {
		return err
	}
	proof, err := VerifyClientState(secure.ConnectionState(), trustedRoots, time.Now())
	if err != nil {
		return err
	}
	if proof.ValidUntil().Before(hardDeadline) {
		hardDeadline = proof.ValidUntil()
	}
	setDeadline := func() error {
		now := time.Now()
		if err := ctx.Err(); err != nil {
			return err
		}
		if !now.Before(hardDeadline) {
			return domain.ErrUnauthorized
		}
		deadline := now.Add(idle)
		if hardDeadline.Before(deadline) {
			deadline = hardDeadline
		}
		return raw.SetDeadline(deadline)
	}
	var op [1]byte
	if err = setDeadline(); err != nil {
		return err
	}
	if _, err = io.ReadFull(secure, op[:]); err != nil {
		return err
	}
	if op[0] != 0x43 {
		return domain.ErrInvalid
	}
	if err = ctx.Err(); err != nil {
		return err
	}
	lease, err := binder.BindStatusConnection(proof)
	if err != nil {
		return err
	}
	if lease == nil {
		return domain.ErrUnauthorized
	}
	defer lease.Close()
	reply := func(value byte) error {
		if err := setDeadline(); err != nil {
			return err
		}
		if err := lease.Check(); err != nil {
			return err
		}
		n, err := secure.Write([]byte{value})
		if err == nil && n != 1 {
			return io.ErrShortWrite
		}
		return err
	}
	if err = reply(0x4f); err != nil {
		return err
	}
	for {
		if err = setDeadline(); err != nil {
			return err
		}
		if _, err = io.ReadFull(secure, op[:]); err != nil {
			if errors.Is(err, io.EOF) {
				return nil
			}
			return err
		}
		if op[0] == directoryOp {
			dir, ok := lease.(ports.DirectoryConnection)
			if minVersion != tls.VersionTLS13 || !ok {
				return domain.ErrUnauthorized
			}
			var command ports.DirectoryCommand
			if err = readDirectoryFrame(secure, &command, maxDirectoryRequest); err != nil {
				return err
			}
			if !command.Valid() {
				return domain.ErrInvalid
			}
			response, e := dir.Execute(command)
			if e != nil {
				return e
			}
			if err = setDeadline(); err != nil {
				return err
			}
			if err = lease.Check(); err != nil {
				return err
			}
			if err = writeDirectoryFrame(secure, response, maxDirectoryResponse); err != nil {
				return err
			}
			continue
		}
		if op[0] != 0x51 {
			return domain.ErrInvalid
		}
		if err = reply(0x50); err != nil {
			return err
		}
	}
}
