//go:build windows

package main

import (
	"bufio"
	"bytes"
	"context"
	"encoding/json"
	"io"
	"universalremote/internal/adapters/identitytls"
	"universalremote/internal/adapters/windowscng"
	"universalremote/internal/domain"
)

// The requested service, CA and public certificate are chosen in the native
// login dialog. The test-only mode still accepts disposable names exclusively.
// No raw signing, bearer tokens, commands, screen data or reconnect protocol.
type loginRequest struct {
	identitytls.ServiceTrustProfile
	Certificate         []byte `json:"certificate"`
	IdentityFingerprint string `json:"identityFingerprint"`
	KeyName             string `json:"keyName,omitempty"`
}

func runStatusLogin(in io.Reader, out io.Writer, test bool) error {
	scan := bufio.NewScanner(in)
	scan.Buffer(make([]byte, 4096), 32768)
	if !scan.Scan() {
		return domain.ErrInvalid
	}
	fields := map[string]bool{"route": true, "port": true, "serviceName": true, "rootDER": true, "certificate": true, "identityFingerprint": true}
	if test {
		fields["keyName"] = true
	}
	var request loginRequest
	if e := decodeStrict(bytes.NewReader(scan.Bytes()), &request, fields); e != nil {
		return e
	}
	record, e := domain.DescribeClientCertificate(request.Certificate)
	if e != nil || record.IdentityID != request.IdentityFingerprint {
		return domain.ErrUnauthorized
	}
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	// Closed parent pipe or any unexpected follow-up aborts the live lease.
	go func() { scan.Scan(); cancel() }()
	return identitytls.MaintainLoopbackStatus(ctx, request.ServiceTrustProfile, request.Certificate,
		func() (identitytls.StatusSigner, error) {
			if test {
				return windowscng.OpenDisposableStatusSigner(request.KeyName)
			}
			return windowscng.OpenLocalIdentityStatusSigner()
		},
		func(receipt identitytls.AuthenticatedStatusReceipt) error {
			return json.NewEncoder(out).Encode(receipt)
		})
}
