package main

import (
	"bufio"
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/x509"
	"crypto/x509/pkix"
	"encoding/json"
	"io"
	"sync"
	"testing"
	"time"
	"universalremote/internal/domain"
)

func localCSR(t *testing.T) []byte {
	t.Helper()
	key, e := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if e != nil {
		t.Fatal(e)
	}
	raw, e := x509.CreateCertificateRequest(rand.Reader, &x509.CertificateRequest{Subject: pkix.Name{CommonName: "OrbiReach Device Enrollment"}, SignatureAlgorithm: x509.ECDSAWithSHA256}, key)
	if e != nil {
		t.Fatal(e)
	}
	return raw
}
func TestOneShotLocalLabProtocol(t *testing.T) {
	csr := localCSR(t)
	req, e := domain.ParseEnrollmentRequest(csr)
	if e != nil {
		t.Fatal(e)
	}
	for _, mode := range []string{"approve", "decline", "wrong-digest", "expired", "closed-input", "duplicate-approval-field", "alias-field"} {
		t.Run(mode, func(t *testing.T) {
			now := time.Now().UTC()
			var mu sync.Mutex
			clock := func() time.Time { mu.Lock(); defer mu.Unlock(); return now }
			inR, inW := io.Pipe()
			outR, outW := io.Pipe()
			defer inR.Close()
			defer inW.Close()
			defer outR.Close()
			defer outW.Close()
			done := make(chan error, 1)
			go func() { err := run(inR, outW, clock); outW.Close(); done <- err }()
			if e := json.NewEncoder(inW).Encode(beginMessage{"begin", csr}); e != nil {
				t.Fatal(e)
			}
			scan := bufio.NewScanner(outR)
			if !scan.Scan() {
				t.Fatal("missing proposal")
			}
			var p proposalMessage
			if e := json.Unmarshal(scan.Bytes(), &p); e != nil || p.Type != "proposal" || p.Mode != "local-lab" || p.RequestDigest != domain.CertificateDigest(csr) || p.IdentityID != req.Fingerprint {
				t.Fatal(p, e)
			}
			approve := mode != "decline"
			decision := decisionMessage{"decide", p.ID, p.RequestDigest, p.IdentityID, &approve}
			if mode == "expired" {
				mu.Lock()
				now = now.Add(91 * time.Second)
				mu.Unlock()
			}
			if mode == "wrong-digest" {
				decision.RequestDigest = "wrong"
			}
			switch mode {
			case "closed-input":
				inW.Close()
			case "duplicate-approval-field":
				raw, _ := json.Marshal(decision)
				raw = append(raw[:len(raw)-1], []byte(",\"approve\":true}\n")...)
				if _, e = inW.Write(raw); e != nil {
					t.Fatal(e)
				}
			case "alias-field":
				raw, _ := json.Marshal(decision)
				raw = append(raw[:len(raw)-1], []byte(",\"Approve\":true}\n")...)
				if _, e = inW.Write(raw); e != nil {
					t.Fatal(e)
				}
			default:
				if e = json.NewEncoder(inW).Encode(decision); e != nil {
					t.Fatal(e)
				}
			}
			if mode == "approve" || mode == "decline" {
				if !scan.Scan() {
					t.Fatal("missing result")
				}
				var result resultMessage
				if e = json.Unmarshal(scan.Bytes(), &result); e != nil || result.Mode != "local-lab" {
					t.Fatal(result, e)
				}
				if mode == "approve" {
					rec, e := domain.DescribeClientCertificate(result.Certificate)
					if e != nil || result.Type != "issued" || rec.CertificateID != result.CertificateID || rec.IdentityID != p.IdentityID || rec.NotAfter.Sub(rec.NotBefore) > 11*time.Minute || result.RequestDigest != p.RequestDigest {
						t.Fatal("incorrect issued result", e)
					}
				} else if result.Type != "declined" || len(result.Certificate) != 0 {
					t.Fatal("denied approval issued")
				}
				if scan.Scan() {
					t.Fatal("more than one result")
				}
				if e = <-done; e != nil {
					t.Fatal(e)
				}
			} else {
				if scan.Scan() {
					t.Fatal("invalid approval unexpectedly produced result")
				}
				if e = <-done; e == nil {
					t.Fatal("invalid approval accepted")
				}
			}
		})
	}
}
func TestNoProposalForInvalidPublicInput(t *testing.T) {
	inR, inW := io.Pipe()
	outR, outW := io.Pipe()
	defer inR.Close()
	defer inW.Close()
	defer outR.Close()
	defer outW.Close()
	done := make(chan error, 1)
	go func() { e := run(inR, outW, time.Now); outW.Close(); done <- e }()
	if e := json.NewEncoder(inW).Encode(beginMessage{"begin", []byte("not a csr")}); e != nil {
		t.Fatal(e)
	}
	if bufio.NewScanner(outR).Scan() {
		t.Fatal("invalid public material received proposal")
	}
	if e := <-done; e == nil {
		t.Fatal("invalid public material accepted")
	}
}
