// This foreground, one-shot local lab performs a single explicit approval
// using an ephemeral CA. No network, private-key file, trust store, persistent
// issuer, or production login path. The native UI owns this subprocess.
package main

import (
	"bufio"
	"bytes"
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/x509"
	"crypto/x509/pkix"
	"encoding/json"
	"fmt"
	"io"
	"math/big"
	"os"
	"path/filepath"
	"time"
	"universalremote/internal/adapters/certificateissuer"
	"universalremote/internal/adapters/persistence"
	"universalremote/internal/application"
	"universalremote/internal/domain"
)

type beginMessage struct {
	Type string `json:"type"`
	CSR  []byte `json:"csr"`
}
type decisionMessage struct {
	Type                string `json:"type"`
	ID                  string `json:"id"`
	RequestDigest       string `json:"requestDigest"`
	IdentityFingerprint string `json:"identityFingerprint"`
	Approve             *bool  `json:"approve"`
}
type proposalMessage struct {
	Type string `json:"type"`
	Mode string `json:"mode"`
	application.LocalEnrollmentProposal
}
type resultMessage struct {
	Type                string `json:"type"`
	Mode                string `json:"mode"`
	Certificate         []byte `json:"certificate,omitempty"`
	CertificateID       string `json:"certificateId,omitempty"`
	IdentityFingerprint string `json:"identityFingerprint,omitempty"`
	RequestDigest       string `json:"requestDigest,omitempty"`
}

func readMessage(scan *bufio.Scanner, target any) error {
	if !scan.Scan() {
		return domain.ErrInvalid
	}
	// Strict object shape, duplicate keys and extra fields rejected. The only
	// data comes from the owning native process, never from a remote peer.
	raw := scan.Bytes()
	d := json.NewDecoder(bytes.NewReader(raw))
	d.DisallowUnknownFields()
	if e := d.Decode(target); e != nil {
		return e
	}
	if e := d.Decode(new(any)); e != io.EOF {
		return domain.ErrInvalid
	}
	keys := map[string]bool{}
	allowed := map[string]bool{}
	switch target.(type) {
	case *beginMessage:
		for _, k := range []string{"type", "csr"} {
			allowed[k] = true
		}
	case *decisionMessage:
		for _, k := range []string{"type", "id", "requestDigest", "identityFingerprint", "approve"} {
			allowed[k] = true
		}
	default:
		return domain.ErrInvalid
	}
	walk := json.NewDecoder(bytes.NewReader(raw))
	token, e := walk.Token()
	if e != nil || token != json.Delim('{') {
		return domain.ErrInvalid
	}
	for walk.More() {
		k, e := walk.Token()
		if e != nil {
			return e
		}
		name, ok := k.(string)
		if !ok || keys[name] || !allowed[name] {
			return domain.ErrInvalid
		}
		keys[name] = true
		var value json.RawMessage
		if e = walk.Decode(&value); e != nil {
			return e
		}
	}
	if len(keys) != len(allowed) {
		return domain.ErrInvalid
	}
	if _, e = walk.Token(); e != nil {
		return e
	}
	return nil
}
func createLab(now time.Time) (*x509.Certificate, *certificateissuer.Issuer, error) {
	key, e := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if e != nil {
		return nil, nil, e
	}
	serial, e := rand.Int(rand.Reader, new(big.Int).Lsh(big.NewInt(1), 128))
	if e != nil || serial.Sign() == 0 {
		return nil, nil, domain.ErrInvalid
	}
	root := &x509.Certificate{
		SerialNumber: serial, Subject: pkix.Name{CommonName: "OrbiReach disposable enrollment lab (not trusted)"},
		NotBefore: now.UTC().Truncate(time.Second).Add(-time.Minute),
		NotAfter:  now.UTC().Truncate(time.Second).Add(10 * time.Minute),
		IsCA:      true, BasicConstraintsValid: true, KeyUsage: x509.KeyUsageCertSign, MaxPathLenZero: true,
	}
	der, e := x509.CreateCertificate(rand.Reader, root, root, &key.PublicKey, key)
	if e != nil {
		return nil, nil, e
	}
	cert, e := x509.ParseCertificate(der)
	if e != nil {
		return nil, nil, e
	}
	issuer, e := certificateissuer.New(cert, key)
	return cert, issuer, e
}
func run(in io.Reader, out io.Writer, clock func() time.Time) error {
	scan := bufio.NewScanner(in)
	scan.Buffer(make([]byte, 4096), 16384)
	var begin beginMessage
	if e := readMessage(scan, &begin); e != nil || begin.Type != "begin" || len(begin.CSR) == 0 || len(begin.CSR) > 4096 {
		return domain.ErrInvalid
	}
	if _, e := domain.ParseEnrollmentRequest(begin.CSR); e != nil {
		return e
	}
	// One unique directory, containing only temporary public metadata. Never
	// read or recreate an existing directory or persist CA private material.
	tmp, e := os.MkdirTemp("", "orbireach-enrollment-lab-")
	if e != nil {
		return e
	}
	defer os.RemoveAll(tmp)
	ledger, e := persistence.InitializeCertificateLedger(filepath.Join(tmp, "ledger"))
	if e != nil {
		return e
	}
	ca, issuer, e := createLab(clock())
	if e != nil {
		return e
	}
	coordinator := application.NewLocalEnrollmentCoordinator(issuer, ledger, clock)
	p, e := coordinator.Begin(begin.CSR)
	if e != nil {
		return e
	}
	encoder := json.NewEncoder(out)
	if e = encoder.Encode(proposalMessage{"proposal", "local-lab", p}); e != nil {
		return e
	}
	var decision decisionMessage
	if e = readMessage(scan, &decision); e != nil || decision.Type != "decide" || decision.Approve == nil {
		return domain.ErrInvalid
	}
	if decision.ID != p.ID || decision.RequestDigest != p.RequestDigest || decision.IdentityFingerprint != p.IdentityID {
		return domain.ErrUnauthorized
	}
	der, e := coordinator.Decide(p, *decision.Approve)
	if e != nil {
		return e
	}
	if !*decision.Approve {
		return encoder.Encode(resultMessage{Type: "declined", Mode: "local-lab"})
	}
	// Independently verify the actual issued leaf against the ephemeral in-memory
	// root and persisted exact admission record. No root is exported or installed.
	leaf, e := x509.ParseCertificate(der)
	if e != nil {
		return e
	}
	roots := x509.NewCertPool()
	roots.AddCert(ca)
	if _, e = leaf.Verify(x509.VerifyOptions{Roots: roots, CurrentTime: clock(), KeyUsages: []x509.ExtKeyUsage{x509.ExtKeyUsageClientAuth}}); e != nil {
		return e
	}
	rec, e := domain.DescribeClientCertificate(der)
	if e != nil || rec.IdentityID != p.IdentityID {
		return domain.ErrUnauthorized
	}
	found, revoked, e := ledger.Lookup(rec.CertificateID)
	if e != nil || revoked || found != rec {
		return domain.ErrUnauthorized
	}
	return encoder.Encode(resultMessage{
		Type: "issued", Mode: "local-lab", Certificate: der, CertificateID: rec.CertificateID,
		IdentityFingerprint: rec.IdentityID, RequestDigest: p.RequestDigest,
	})
}
func main() {
	if len(os.Args) == 2 && os.Args[1] == "--status-diagnostic" {
		timer := time.AfterFunc(5*time.Second, func() { _ = os.Stdin.Close() })
		defer timer.Stop()
		if e := runStatusDiagnostic(os.Stdin, os.Stdout); e != nil {
			fmt.Fprintln(os.Stderr, "local status diagnostic failed")
			os.Exit(2)
		}
		return
	}
	if len(os.Args) != 1 {
		fmt.Fprintln(os.Stderr, "local lab requires stdin protocol")
		os.Exit(2)
	}
	// Parent closing stdin also cancels the foreground operation; hard bound for
	// an abandoned proposal. Closing the pipe never approves or issues.
	timer := time.AfterFunc(110*time.Second, func() { _ = os.Stdin.Close() })
	defer timer.Stop()
	if e := run(os.Stdin, os.Stdout, time.Now); e != nil {
		fmt.Fprintln(os.Stderr, "local enrollment lab declined or failed")
		os.Exit(2)
	}
}
