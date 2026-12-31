//go:build windows

package main

import (
	"context"
	"encoding/json"
	"io"
	"universalremote/internal/adapters/identitytls"
	"universalremote/internal/adapters/windowscng"
	"universalremote/internal/domain"
)

type diagnosticRequest struct {
	identitytls.ServiceTrustProfile
	Certificate []byte `json:"certificate"`
	KeyName     string `json:"keyName"`
}

func runAuthenticatedDiagnostic(in io.Reader, out io.Writer) error {
	var request diagnosticRequest
	if e := decodeStrict(in, &request, map[string]bool{
		"route": true, "port": true, "serviceName": true, "rootDER": true, "certificate": true, "keyName": true,
	}); e != nil {
		return e
	}
	if request.Route != "127.0.0.1" || request.ServiceName != "orbireach-status.test" || len(request.Certificate) == 0 || len(request.Certificate) > 8192 {
		return domain.ErrInvalid
	}
	receipt, e := identitytls.AuthenticateLoopbackStatus(context.Background(), request.ServiceTrustProfile, request.Certificate,
		func() (identitytls.StatusSigner, error) {
			signer, err := windowscng.OpenDisposableStatusSigner(request.KeyName)
			if err != nil {
				return nil, err
			}
			return signer, nil
		})
	if e != nil {
		return e
	}
	return json.NewEncoder(out).Encode(receipt)
}
