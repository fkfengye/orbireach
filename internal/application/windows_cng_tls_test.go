package application

import (
	"bufio"
	"context"
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/tls"
	"crypto/x509"
	"crypto/x509/pkix"
	"encoding/base64"
	"errors"
	"fmt"
	"io"
	"math/big"
	"net"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strings"
	"testing"
	"time"
	"universalremote/internal/adapters/certificateissuer"
	"universalremote/internal/adapters/identitytls"
	"universalremote/internal/adapters/persistence"
	"universalremote/internal/domain"
)

// Optional Windows integration test. The CA and server key are ephemeral;
// the disposable Windows probe generates its own non-exportable CNG key.
// Nothing in the production Hub starts a listener or invokes this test.
func TestWindowsCNGMutualTLSLoopback(t *testing.T) {
	probe := os.Getenv("ORBIREACH_WINDOWS_TLS_PROBE")
	if probe == "" || runtime.GOOS != "windows" {
		t.Skip("run desktop/test-windows-tls.ps1 on Windows")
	}
	now := time.Now().UTC()
	generate := func() *ecdsa.PrivateKey {
		t.Helper()
		k, err := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
		if err != nil {
			t.Fatal(err)
		}
		return k
	}
	issue := func(template, issuer *x509.Certificate, pub any, key *ecdsa.PrivateKey) *x509.Certificate {
		t.Helper()
		der, err := x509.CreateCertificate(rand.Reader, template, issuer, pub, key)
		if err != nil {
			t.Fatal(err)
		}
		cert, err := x509.ParseCertificate(der)
		if err != nil {
			t.Fatal(err)
		}
		return cert
	}
	template := func(serial int64, name string) *x509.Certificate {
		return &x509.Certificate{SerialNumber: big.NewInt(serial), Subject: pkix.Name{CommonName: name}, NotBefore: now.Add(-time.Minute), NotAfter: now.Add(10 * time.Minute), KeyUsage: x509.KeyUsageDigitalSignature, BasicConstraintsValid: true}
	}
	caKey := generate()
	caT := template(1, "OrbiReach lab client CA")
	caT.NotAfter = now.Add(5 * time.Minute)
	caT.IsCA = true
	caT.KeyUsage = x509.KeyUsageCertSign
	ca := issue(caT, caT, &caKey.PublicKey, caKey)
	roots := x509.NewCertPool()
	roots.AddCert(ca)
	foreignKey := generate()
	foreignT := template(2, "OrbiReach foreign lab CA")
	foreignT.IsCA = true
	foreignT.KeyUsage = x509.KeyUsageCertSign
	foreign := issue(foreignT, foreignT, &foreignKey.PublicKey, foreignKey)
	serverKey := generate()
	serverT := template(3, "orbireach.test")
	serverT.DNSNames = []string{"orbireach.test"}
	serverT.ExtKeyUsage = []x509.ExtKeyUsage{x509.ExtKeyUsageServerAuth}
	server := issue(serverT, serverT, &serverKey.PublicKey, serverKey)
	config := &tls.Config{Certificates: []tls.Certificate{{Certificate: [][]byte{server.Raw}, PrivateKey: serverKey}},
		ClientAuth: tls.RequireAndVerifyClientCert, ClientCAs: roots, MinVersion: tls.VersionTLS12,
		MaxVersion: tls.VersionTLS12, SessionTicketsDisabled: true}
	encode := base64.StdEncoding.EncodeToString
	var serial int64 = 10
	run := func(t *testing.T, mode string) identitytls.ClientIdentity {
		t.Helper()
		ctx, cancel := context.WithTimeout(context.Background(), 20*time.Second)
		defer cancel()
		cmd := exec.CommandContext(ctx, probe)
		in, err := cmd.StdinPipe()
		if err != nil {
			t.Fatal(err)
		}
		out, err := cmd.StdoutPipe()
		if err != nil {
			t.Fatal(err)
		}
		var stderr strings.Builder
		cmd.Stderr = &stderr
		if err = cmd.Start(); err != nil {
			t.Fatal(err)
		}
		waited := false
		defer func() {
			if !waited {
				in.Close()
				cmd.Wait()
			}
		}()
		scan := bufio.NewScanner(out)
		if !scan.Scan() {
			t.Fatal("no CNG CSR", scan.Err())
		}
		raw, err := base64.StdEncoding.DecodeString(scan.Text())
		if err != nil {
			t.Fatal("bad probe CSR", err)
		}
		req, err := domain.ParseEnrollmentRequest(raw)
		if err != nil {
			t.Fatal(err)
		}
		csr, err := x509.ParseCertificateRequest(raw)
		if err != nil {
			t.Fatal(err)
		}
		serial++
		leafT := template(serial, "disposable client")
		leafT.ExtKeyUsage = []x509.ExtKeyUsage{x509.ExtKeyUsageClientAuth}
		issuer, signer, pub := ca, caKey, csr.PublicKey
		if mode == "foreign" {
			issuer, signer = foreign, foreignKey
		}
		if mode == "expired" {
			leafT.NotBefore = now.Add(-10 * time.Minute)
			leafT.NotAfter = now.Add(-time.Minute)
		}
		if mode == "wrong-usage" {
			leafT.ExtKeyUsage = []x509.ExtKeyUsage{x509.ExtKeyUsageServerAuth}
		}
		if mode == "wrong-key" {
			pub = &generate().PublicKey
		}
		leaf := issue(leafT, issuer, pub, signer)
		var enrollment *certificateEnrollment
		var ledgerPath string
		if mode == "admitted" {
			restricted, e := certificateissuer.New(ca, caKey)
			if e != nil {
				t.Fatal(e)
			}
			ledgerPath = filepath.Join(t.TempDir(), "ledger")
			ledger, e := persistence.InitializeCertificateLedger(ledgerPath)
			if e != nil {
				t.Fatal(e)
			}
			enrollment = newCertificateEnrollment(restricted, ledger, time.Now)
			leaf, e = x509.ParseCertificate(issueApproved(t, enrollment, raw))
			if e != nil {
				t.Fatal(e)
			}
		}
		certText, pin, target := encode(leaf.Raw), encode(server.Raw), "orbireach.test"
		if mode == "missing" {
			certText = "-"
		}
		if mode == "bad-encoding" {
			certText = encode(raw)
		}
		expected := "match"
		if mode == "wrong-fingerprint" {
			expected = "mismatch"
		}
		if mode == "wrong-pin" {
			pin = encode(foreign.Raw)
		}
		if mode == "wrong-name" {
			target = "wrong.test"
		}
		listener, err := net.ListenTCP("tcp4", &net.TCPAddr{IP: net.IPv4(127, 0, 0, 1)})
		if err != nil {
			t.Fatal(err)
		}
		defer listener.Close()
		if mode == "wrong-key" || mode == "bad-encoding" || mode == "wrong-fingerprint" {
			listener.SetDeadline(time.Now().Add(2 * time.Second))
		} else {
			listener.SetDeadline(time.Now().Add(8 * time.Second))
		}
		probeMode := "handshake"
		if mode == "admitted" {
			probeMode = "connection-status"
		}
		if _, err = fmt.Fprintf(in, "%d\n%s\n%s\n%s\n%s\n%s\n", listener.Addr().(*net.TCPAddr).Port, certText, pin, target, expected, probeMode); err != nil {
			t.Fatal(err)
		}
		in.Close()
		var verified identitytls.ClientIdentity
		conn, acceptErr := listener.AcceptTCP()
		var handshakeErr, readyErr error
		var serverVerified bool
		if acceptErr == nil {
			conn.SetDeadline(time.Now().Add(5 * time.Second))
			secure := tls.Server(conn, config)
			handshakeErr = secure.Handshake()
			if handshakeErr == nil {
				state := secure.ConnectionState()
				if state.HandshakeComplete && len(state.VerifiedChains) > 0 && len(state.PeerCertificates) == 1 {
					serverVerified = true
					// SChannel may reject the server certificate after the
					// server has verified the client. Only a post-validation
					// lab acknowledgement is handed to the application test.
					var ready [1]byte
					_, readyErr = io.ReadFull(secure, ready[:])
					if readyErr == nil && ready[0] != 0x43 {
						readyErr = errors.New("unexpected laboratory acknowledgment")
					}
					if readyErr == nil {
						verified, err = identitytls.VerifyClientState(state, roots, time.Now())
						if err != nil {
							t.Error("identity adapter rejected verified TLS state", err)
						}
						// Feed actual state to the guard with one altered security
						// prerequisite at a time. None may yield identity.
						for name, altered := range map[string]tls.ConnectionState{
							"incomplete":   func() tls.ConnectionState { v := state; v.HandshakeComplete = false; return v }(),
							"resumed":      func() tls.ConnectionState { v := state; v.DidResume = true; return v }(),
							"unverified":   func() tls.ConnectionState { v := state; v.VerifiedChains = nil; return v }(),
							"old protocol": func() tls.ConnectionState { v := state; v.Version = tls.VersionTLS11; return v }(),
							"missing leaf": func() tls.ConnectionState { v := state; v.PeerCertificates = nil; return v }(),
						} {
							if i, e := identitytls.VerifyClientState(altered, roots, time.Now()); e == nil || i.Fingerprint() != "" {
								t.Errorf("adapter accepted %s", name)
							}
						}
						if i, e := identitytls.VerifyClientState(state, x509.NewCertPool(), time.Now()); e == nil || i.Fingerprint() != "" {
							t.Error("adapter accepted unrelated issuer set")
						}
						if i, e := identitytls.VerifyClientState(state, roots, now.Add(time.Hour)); e == nil || i.Fingerprint() != "" {
							t.Error("adapter accepted expired identity")
						}
						copy := verified.PublicKeyDER()
						if len(copy) == 0 {
							t.Error("empty identity proof")
						} else {
							copy[0] ^= 1
						}
						if fp, e := domain.P256PublicFingerprint(verified.PublicKeyDER()); e != nil || fp != verified.Fingerprint() {
							t.Error("adapter exposed mutable identity", e)
						}
						if verified.Fingerprint() != "" {
							// Exercise the actual connection boundary before and
							// after the disposable native peer closes it.
							liveRegistry, e := OpenIdentityRegistry(&faultIdentityStore{snapshot: domain.EmptyIdentitySnapshot()}, time.Now)
							if e != nil {
								t.Fatal(e)
							}
							liveService := newTrustGuardedService(secret, time.Now, liveRegistry)
							if enrollment != nil {
								liveService = newCertificateGuardedService(secret, time.Now, liveRegistry, enrollment)
							}
							var credentials Credentials
							var handle string
							var boundConnection *certificateConnection
							if enrollment != nil {
								boundConnection, e = liveService.openCertificateConnection(verified, "native fixture", false)
								if e != nil {
									t.Fatal(e)
								}
								if _, e = boundConnection.Poll(); e != nil {
									t.Fatal("connection-scoped poll after actual Windows TLS", e)
								}
								if len(liveService.tokens) != 0 {
									t.Fatal("certificate connection minted legacy bearer")
								}
								if _, e = liveService.Poll(boundConnection.device.ID); !errors.Is(e, ErrUnauthorized) {
									t.Fatal("public ID used as credential", e)
								}
							} else {
								d, e := liveRegistry.RecordVerifiedDeviceForAlgorithm(domain.P256PublicIdentityAlgorithm, verified.PublicKeyDER(), "native fixture")
								if e != nil {
									t.Fatal(e)
								}
								credentials, e = liveService.Register(secret, "native fixture", false)
								if e != nil {
									t.Fatal(e)
								}
								handle, e = liveService.bindVerifiedIdentity(credentials.Token, d.ID, verified.ValidUntil())
								if e != nil {
									t.Fatal(e)
								}
								if e = liveService.checkVerifiedConnection(credentials.Token, handle); e != nil {
									t.Fatal("live lease", e)
								}
							}

							if _, e = secure.Write([]byte{0x4f}); e != nil {
								t.Fatal("ack", e)
							}
							if boundConnection != nil {
								// Actual encrypted in-connection status byte;
								// no bearer credential or device ID is sent.
								var op [1]byte
								if _, e = io.ReadFull(secure, op[:]); e != nil || op[0] != 0x51 {
									t.Fatal("expected native status request", e)
								}
								status, e := boundConnection.Poll()
								if e != nil || len(status.Devices) != 1 || status.Devices[0].ID != boundConnection.device.ID {
									t.Fatal("bound status denied", e)
								}
								if _, e = secure.Write([]byte{0x50}); e != nil {
									t.Fatal(e)
								}
								t.Log("native encrypted status request dispatched through exact connection")
							}
							var after [1]byte
							n, closeErr := secure.Read(after[:])
							if n != 0 || (!errors.Is(closeErr, io.EOF) && !errors.Is(closeErr, io.ErrUnexpectedEOF)) {
								t.Fatal("native close not observed", n, closeErr)
							}
							if boundConnection != nil {
								boundConnection.Close()
								if _, e = boundConnection.Poll(); !errors.Is(e, ErrUnauthorized) {
									t.Fatal("closed native TLS connection left login active", e)
								}
								if _, e = liveService.openCertificateConnection(verified, "replay", false); !errors.Is(e, ErrUnauthorized) {
									t.Fatal("replayed native proof", e)
								}
							} else {
								liveService.disconnectVerifiedConnection(handle)
								if _, e = liveService.Poll(credentials.Token); !errors.Is(e, ErrUnauthorized) {
									t.Fatal("native disconnect left login active", e)
								}
							}

							t.Logf("live CNG connection: TLS version=%#x -> observed close -> login revoked", state.Version)
							if enrollment != nil {
								if e = liveService.revokeCertificate(verified.CertificateID()); e != nil {
									t.Fatal(e)
								}
								reopened, e := persistence.OpenCertificateLedger(ledgerPath)
								if e != nil {
									t.Fatal(e)
								}
								rec, revoked, e := reopened.Lookup(verified.CertificateID())
								if e != nil || !revoked || rec.IdentityID != verified.Fingerprint() {
									t.Fatal("native certificate revocation not durable", e)
								}
								t.Log("Windows CNG CSR -> explicit synthetic approval -> recorded certificate -> actual TLS -> persisted revocation")
							}
						}
					}
				}
			}
			conn.Close()
		}
		var lines []string
		for scan.Scan() {
			lines = append(lines, scan.Text())
		}
		err = cmd.Wait()
		waited = true
		report := strings.Join(lines, " | ")
		t.Logf("%s: %s; accept=%v; handshake=%v; server verified client=%v; ready=%v", mode, report, acceptErr, handshakeErr, serverVerified, readyErr)
		if scan.Err() != nil || ctx.Err() != nil || !strings.HasSuffix(report, "CLEAN") || strings.Contains(report, "FAIL") {
			t.Fatal("inconclusive probe", report, scan.Err(), ctx.Err(), stderr.String())
		}
		if mode == "valid" || mode == "admitted" {
			if err != nil || verified.Fingerprint() == "" || !strings.Contains(report, "PASS TLS Tls12") {
				t.Fatal("mutual TLS failed", err, report, handshakeErr, acceptErr)
			}
			if mode == "admitted" && !strings.Contains(report, "PASS CONNECTION STATUS") {
				t.Fatal("native application exchange not observed", report)
			}
			if !verified.ValidUntil().Equal(ca.NotAfter) {
				t.Fatal("proof lifetime exceeded issuer", verified.ValidUntil(), ca.NotAfter)
			}
			if verified.Fingerprint() != req.Fingerprint {
				t.Fatal("verified certificate does not match CNG CSR")
			}
			return verified
		}
		var exit *exec.ExitError
		if verified.Fingerprint() != "" || !errors.As(err, &exit) || exit.ExitCode() != 3 || !strings.Contains(report, "DENIED") {
			t.Fatal("invalid credential not explicitly denied", report, err)
		}
		if mode == "wrong-key" || mode == "bad-encoding" || mode == "wrong-fingerprint" {
			if !strings.Contains(report, "DENIED certificate bind") && !strings.Contains(report, "DENIED cryptography") {
				t.Fatal("wrong key not rejected at binding")
			}
		} else if mode == "wrong-pin" || mode == "wrong-name" {
			if acceptErr != nil || !strings.Contains(report, "SERVER_VALIDATION_REJECTED") {
				t.Fatal("no observed server certificate rejection", report, acceptErr)
			}
			if handshakeErr == nil && readyErr == nil {
				t.Fatal("client sent acknowledgment despite rejected server certificate")
			}
			if ne, ok := readyErr.(net.Error); ok && ne.Timeout() {
				t.Fatal("timeout is not client refusal", readyErr)
			}
		} else {
			if acceptErr != nil || handshakeErr == nil {
				t.Fatal("no observed TLS refusal", acceptErr, handshakeErr)
			}
			if ne, ok := handshakeErr.(net.Error); ok && ne.Timeout() {
				t.Fatal("timeout is not authentication refusal", handshakeErr)
			}
		}
		return identitytls.ClientIdentity{}
	}
	for _, mode := range []string{"missing", "foreign", "expired", "wrong-usage", "wrong-key", "bad-encoding", "wrong-fingerprint", "wrong-pin", "wrong-name"} {
		t.Run(mode, func(t *testing.T) { run(t, mode) })
	}
	// A real Windows TLS proof is passed to the isolated application trust
	// gate; the following pair/session actions are synthetic state-machine votes,
	// not a physical device or media test.
	run(t, "admitted")
	aCert, bCert := run(t, "valid"), run(t, "valid")
	registry, err := OpenIdentityRegistry(&faultIdentityStore{snapshot: domain.EmptyIdentitySnapshot()}, time.Now)
	if err != nil {
		t.Fatal(err)
	}
	s := newTrustGuardedService(secret, time.Now, registry)
	bind := func(cert identitytls.ClientIdentity, name string) Credentials {
		t.Helper()
		d, e := registry.RecordVerifiedDeviceForAlgorithm(domain.P256PublicIdentityAlgorithm, cert.PublicKeyDER(), name)
		if e != nil {
			t.Fatal(e)
		}
		login, e := s.Register(secret, name, true)
		if e != nil {
			t.Fatal(e)
		}
		if _, e = s.bindVerifiedIdentity(login.Token, d.ID, cert.ValidUntil()); e != nil {
			t.Fatal(e)
		}
		return login
	}
	a, b := bind(aCert, "fixture A"), bind(bCert, "fixture B")
	if _, err = s.Request(a.Token, b.Device.ID); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("unpaired CNG identity allowed view", err)
	}
	p := beginAndApprove(t, s, a, b)
	if _, err = s.Request(a.Token, b.Device.ID); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("one vote allowed view", err)
	}
	if err = s.decidePairing(b.Token, p.ID, true); err != nil {
		t.Fatal(err)
	}
	ss, err := s.Request(a.Token, b.Device.ID)
	if err != nil || ss.State != domain.Requested {
		t.Fatal(ss, err)
	}
	if err = s.Signal(a.Token, ss.ID, "offer", "v=0"); !errors.Is(err, ErrConflict) {
		t.Fatal("pair bypassed current consent", err)
	}
	if _, err = s.Decide(b.Token, ss.ID, true); err != nil {
		t.Fatal(err)
	}
	if err = s.End(b.Token, ss.ID); err != nil {
		t.Fatal(err)
	}
	if err = s.Signal(a.Token, ss.ID, "offer", "v=0"); !errors.Is(err, ErrConflict) {
		t.Fatal("stopped session allowed negotiation", err)
	}
	t.Log("two CNG proofs -> explicit synthetic pair -> per-session consent -> closed")
}
