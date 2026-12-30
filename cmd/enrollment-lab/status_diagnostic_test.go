package main

import (
	"bufio"
	"bytes"
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/tls"
	"crypto/x509"
	"crypto/x509/pkix"
	"encoding/json"
	"io"
	"net"
	"strconv"
	"testing"
	"time"
	"universalremote/internal/domain"
)

func TestStatusDiagnosticRequiresActualStatusAndClose(t *testing.T) {
	for _, mode := range []string{"success", "no-status", "invalid-ready"} {
		t.Run(mode, func(t *testing.T) {
			key, e := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
			if e != nil {
				t.Fatal(e)
			}
			csr, e := x509.CreateCertificateRequest(rand.Reader, &x509.CertificateRequest{Subject: pkix.Name{CommonName: "OrbiReach Device Enrollment"}, SignatureAlgorithm: x509.ECDSAWithSHA256}, key)
			if e != nil {
				t.Fatal(e)
			}
			req, e := domain.ParseEnrollmentRequest(csr)
			if e != nil {
				t.Fatal(e)
			}
			input, _ := json.Marshal(beginMessage{"status-diagnostic", csr})
			output, writer := io.Pipe()
			defer output.Close()
			done := make(chan error, 1)
			go func() {
				e := runStatusDiagnostic(bytes.NewReader(append(input, '\n')), writer)
				writer.Close()
				done <- e
			}()
			scan := bufio.NewScanner(output)
			if !scan.Scan() {
				t.Fatal("no challenge")
			}
			var challenge statusChallenge
			if e = json.Unmarshal(scan.Bytes(), &challenge); e != nil || challenge.Type != "status-challenge" || challenge.IdentityFingerprint != req.Fingerprint || challenge.RequestDigest != domain.CertificateDigest(csr) {
				t.Fatal(challenge, e)
			}
			server, e := x509.ParseCertificate(challenge.ServerCertificate)
			if e != nil {
				t.Fatal(e)
			}
			roots := x509.NewCertPool()
			roots.AddCert(server)
			raw, e := net.DialTimeout("tcp4", net.JoinHostPort("127.0.0.1", strconv.Itoa(challenge.Port)), time.Second)
			if e != nil {
				t.Fatal(e)
			}
			raw.SetDeadline(time.Now().Add(5 * time.Second))
			cli := tls.Client(raw, &tls.Config{RootCAs: roots, ServerName: "orbireach-status.test", Certificates: []tls.Certificate{{Certificate: [][]byte{challenge.Certificate}, PrivateKey: key}}, MinVersion: tls.VersionTLS12})
			defer raw.Close()
			if e = cli.Handshake(); e != nil {
				t.Fatal(e)
			}
			if mode == "invalid-ready" {
				cli.Write([]byte{0xff})
			} else {
				if _, e = cli.Write([]byte{0x43}); e != nil {
					t.Fatal(e)
				}
				var ack [1]byte
				if _, e = io.ReadFull(cli, ack[:]); e != nil || ack[0] != 0x4f {
					t.Fatal(ack, e)
				}
				if mode == "success" {
					cli.Write([]byte{0x51})
					if _, e = io.ReadFull(cli, ack[:]); e != nil || ack[0] != 0x50 {
						t.Fatal(ack, e)
					}
				}
			}
			cli.Close()
			if mode == "success" {
				if !scan.Scan() {
					t.Fatal("no final receipt")
				}
				var result statusReceipt
				if e = json.Unmarshal(scan.Bytes(), &result); e != nil || result.Type != "status-complete" || result.IdentityFingerprint != req.Fingerprint || !result.Closed {
					t.Fatal(result, e)
				}
			} else if scan.Scan() {
				t.Fatal("false success receipt")
			}
			if scan.Scan() {
				t.Fatal("extra receipt")
			}
			e = <-done
			if (e == nil) != (mode == "success") {
				t.Fatal("wrong outcome", e)
			}
		})
	}
}
