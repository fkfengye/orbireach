package main

import (
	"context"
	"crypto/tls"
	"errors"
	"io"
	"net"
	"time"

	"universalremote/internal/adapters/identitytls"
	"universalremote/internal/application"
	"universalremote/internal/domain"
	"universalremote/internal/ports"
)

// 标识仅供本进程关联连接日志，不参与认证，不写入客户端协议或公开配置。
func (d *identityDeployment) serveConnection(ctx context.Context, c *net.TCPConn, binder ports.StatusConnectionBinder, scope identitytls.LANScope) {
	start := time.Now()
	traceID, err := application.RandomID(16)
	if err != nil {
		d.logger.Warn("directory.trace", "reason", "random_unavailable")
		traceID = "unavailable"
	}
	mode := "loopback"
	if d.cfg.isLAN() {
		mode = "lan"
		err = identitytls.ServeProvisionedLANStatus(ctx, c, d.server, d.roots, binder, 5*time.Second, scope)
	} else {
		err = identitytls.ServeProvisionedLoopbackStatus(ctx, c, d.server, d.roots, binder, 5*time.Second)
	}
	log := d.logger.With("traceId", traceID, "mode", mode, "elapsedMs", time.Since(start).Milliseconds())
	reason := connectionReason(err)
	if reason == "closed" || reason == "cancelled" {
		log.Info("directory.closed", "reason", reason)
		return
	}
	log.Warn("directory.failed", "reason", reason)
}

// TLS 与网络异常文本可能带有证书、地址或入站数据，只输出白名单原因。
func connectionReason(err error) string {
	var timeout net.Error
	var malformed tls.RecordHeaderError
	var unverified *tls.CertificateVerificationError
	switch {
	case err == nil, errors.Is(err, io.EOF):
		return "closed"
	case errors.Is(err, context.Canceled), errors.Is(err, net.ErrClosed):
		return "cancelled"
	case errors.As(err, &timeout) && timeout.Timeout():
		return "timeout"
	case errors.As(err, &malformed), errors.As(err, &unverified):
		return "tls"
	case errors.Is(err, domain.ErrUnauthorized):
		return "unauthorized"
	case errors.Is(err, domain.ErrConflict):
		return "conflict"
	case errors.Is(err, domain.ErrInvalid):
		return "protocol"
	case errors.Is(err, domain.ErrLimit):
		return "limit"
	default:
		return "transport"
	}
}
