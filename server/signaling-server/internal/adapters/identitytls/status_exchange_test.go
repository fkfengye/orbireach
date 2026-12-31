package identitytls

import (
	"bytes"
	"context"
	"errors"
	"net"
	"testing"
	"time"
	"universalremote/internal/domain"
	"universalremote/internal/ports"
)

type partialStatusLease struct{ closes int }

func (l *partialStatusLease) Check() error { return domain.ErrUnauthorized }
func (l *partialStatusLease) Close()       { l.closes++ }

type partialStatusBinder struct{ lease *partialStatusLease }

func (b partialStatusBinder) BindStatusConnection(ports.VerifiedPeerProof) (ports.StatusConnection, error) {
	return b.lease, domain.ErrUnauthorized
}

func TestPartialStatusBindRetiresLease(t *testing.T) {
	// 纯内存传输；检查失败的所有权，不连接或授权任何设备。
	left, right := net.Pipe()
	defer left.Close()
	defer right.Close()
	lease := &partialStatusLease{}
	deadline := statusDeadline{ctx: context.Background(), raw: left, hardUntil: time.Now().Add(time.Second), idle: time.Second}
	got, err := bindReadyStatus(bytes.NewReader([]byte{0x43}), deadline, partialStatusBinder{lease}, nil)
	if got != nil || !errors.Is(err, domain.ErrUnauthorized) || lease.closes != 1 {
		t.Fatalf("partial bind must close once without granting status: closes=%d", lease.closes)
	}
}
