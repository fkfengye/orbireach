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
	"universalremote/internal/ports"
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
	return runLogin(in, out, test, false)
}
func runDirectoryLogin(in io.Reader, out io.Writer, test bool) error {
	return runLogin(in, out, test, true)
}
func runLogin(in io.Reader, out io.Writer, test, directory bool) error {
	scan := bufio.NewScanner(in)
	scan.Buffer(make([]byte, 4096), 131073)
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
	// Closed parent pipe, malformed command or command overflow aborts
	// the connection. Status-only callers still accept no follow-up input.
	commands := make(chan ports.DirectoryCommand, 1)
	go func() {
		defer cancel()
		for scan.Scan() {
			if !directory {
				return
			}
			var cmd ports.DirectoryCommand
			if e := decodeStrictLimit(bytes.NewReader(scan.Bytes()), &cmd, map[string]bool{
				"op": true, "peerId": true, "fingerprint": true, "proposalId": true,
				"sessionId": true, "signalKind": true, "sdp": true,
			}, 131072); e != nil || !cmd.Valid() {
				return
			}
			select {
			case commands <- cmd:
			case <-ctx.Done():
				return
			default:
				return
			}
		}
	}()
	open := func() (identitytls.StatusSigner, error) {
		if test {
			return windowscng.OpenDisposableStatusSigner(request.KeyName)
		}
		return windowscng.OpenLocalIdentityStatusSigner()
	}
	if !directory {
		return identitytls.MaintainLoopbackStatus(ctx, request.ServiceTrustProfile, request.Certificate, open,
			func(receipt identitytls.AuthenticatedStatusReceipt) error {
				return json.NewEncoder(out).Encode(receipt)
			})
	}
	maintain := identitytls.MaintainPrivateDirectory
	if test {
		maintain = identitytls.MaintainLoopbackDirectory
	}
	return maintain(ctx, request.ServiceTrustProfile, request.Certificate, open,
		func() ports.DirectoryCommand {
			select {
			case cmd := <-commands:
				return cmd
			default:
				return ports.DirectoryCommand{Op: "list"}
			}
		},
		func(receipt identitytls.AuthenticatedStatusReceipt, response ports.DirectoryResponse) error {
			return json.NewEncoder(out).Encode(struct {
				identitytls.AuthenticatedStatusReceipt
				Directory ports.DirectoryResponse `json:"directory"`
			}{receipt, response})
		})
}
