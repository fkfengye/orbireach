package identitytls

import (
	"context"
	"io"
	"net"
	"time"
	"universalremote/internal/domain"
	"universalremote/internal/ports"
)

// 仅保持既有连接的短时读写界限，不改变握手与授权的绝对期限。
type statusDeadline struct {
	ctx       context.Context
	raw       net.Conn
	hardUntil time.Time
	idle      time.Duration
}

func (d statusDeadline) set() error {
	if err := d.ctx.Err(); err != nil {
		return err
	}
	now := time.Now()
	if !now.Before(d.hardUntil) {
		return domain.ErrUnauthorized
	}
	limit := now.Add(d.idle)
	if d.hardUntil.Before(limit) {
		limit = d.hardUntil
	}
	return d.raw.SetDeadline(limit)
}

type statusClientExchange struct {
	secure   io.ReadWriter
	deadline statusDeadline
}

func (c statusClientExchange) exchange(op, expected byte) error {
	if err := c.deadline.set(); err != nil {
		return err
	}
	if err := writeStatusByte(c.secure, op); err != nil {
		return err
	}
	var reply [1]byte
	if _, err := io.ReadFull(c.secure, reply[:]); err != nil {
		return err
	}
	if reply[0] != expected {
		return domain.ErrUnauthorized
	}
	return nil
}

func writeStatusByte(w io.Writer, value byte) error {
	n, err := w.Write([]byte{value})
	if err == nil && n != 1 {
		return io.ErrShortWrite
	}
	return err
}

func (c statusClientExchange) maintain(status AuthenticatedStatusReceipt, observe func(AuthenticatedStatusReceipt) error,
	next func() ports.DirectoryCommand, directory func(AuthenticatedStatusReceipt, ports.DirectoryResponse) error) error {
	ticker := time.NewTicker(time.Second)
	defer ticker.Stop()
	ctx := c.deadline.ctx
	for {
		if err := ctx.Err(); err != nil {
			return err
		}
		if !time.Now().Before(c.deadline.hardUntil) {
			return domain.ErrUnauthorized
		}
		if err := c.observe(status, observe, next, directory); err != nil {
			return err
		}
		select {
		case <-ctx.Done():
			return ctx.Err()
		case <-ticker.C:
		}
		if err := c.exchange(0x51, 0x50); err != nil {
			return err
		}
	}
}

func (c statusClientExchange) observe(status AuthenticatedStatusReceipt, observe func(AuthenticatedStatusReceipt) error,
	next func() ports.DirectoryCommand, directory func(AuthenticatedStatusReceipt, ports.DirectoryResponse) error) error {
	if directory == nil {
		return observe(status)
	}
	if err := c.deadline.set(); err != nil {
		return err
	}
	response, err := exchangeDirectory(c.secure, next(), status.IdentityFingerprint)
	if err != nil {
		return err
	}
	if c.deadline.ctx.Err() != nil || !time.Now().Before(c.deadline.hardUntil) {
		return domain.ErrUnauthorized
	}
	return directory(status, response)
}
