// Local read-only inspection command. It accepts only bounded public DER on
// stdin; it has no path argument, network, signer, key store, or authorization.
package main

import (
	"encoding/json"
	"fmt"
	"io"
	"os"
	"time"
	"universalremote/internal/domain"
)

type inspection struct {
	Version             int    `json:"version"`
	Kind                string `json:"kind"`
	IdentityFingerprint string `json:"identityFingerprint"`
	DocumentFingerprint string `json:"documentFingerprint"`
	NotBefore           string `json:"notBefore"`
	NotAfter            string `json:"notAfter"`
}

func inspect(args []string, r io.Reader, w io.Writer) error {
	if len(args) != 1 || (args[0] != "csr" && args[0] != "certificate") {
		return domain.ErrInvalid
	}
	max := 8192
	if args[0] == "csr" {
		max = 4096
	}
	raw, e := io.ReadAll(io.LimitReader(r, int64(max+1)))
	if e != nil {
		return e
	}
	if len(raw) == 0 || len(raw) > max {
		return domain.ErrInvalid
	}
	result := inspection{Version: 1, Kind: args[0], DocumentFingerprint: domain.CertificateDigest(raw)}
	if args[0] == "csr" {
		req, e := domain.ParseEnrollmentRequest(raw)
		if e != nil {
			return e
		}
		result.IdentityFingerprint = req.Fingerprint
	} else {
		cert, e := domain.DescribeClientCertificate(raw)
		if e != nil {
			return e
		}
		result.IdentityFingerprint = cert.IdentityID
		result.NotBefore = cert.NotBefore.UTC().Format(time.RFC3339)
		result.NotAfter = cert.NotAfter.UTC().Format(time.RFC3339)
	}
	// Public metadata ONLY; signer, chain, revocation and consent remain separate.
	return json.NewEncoder(w).Encode(result)
}
func main() {
	if e := inspect(os.Args[1:], os.Stdin, os.Stdout); e != nil {
		fmt.Fprintln(os.Stderr, "public DER inspection failed")
		os.Exit(2)
	}
}
