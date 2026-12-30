package application

import (
	"bytes"
	"context"
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/tls"
	"crypto/x509"
	"crypto/x509/pkix"
	"encoding/json"
	"math/big"
	"net"
	"net/netip"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"testing"
	"time"
	"universalremote/internal/adapters/certificateissuer"
	"universalremote/internal/adapters/identitytls"
	"universalremote/internal/adapters/persistence"
	"universalremote/internal/domain"
	"universalremote/internal/ports"
)

func TestJavaMobileDirectoryInterop(t *testing.T) {
	cp := os.Getenv("ORBIREACH_JAVA_MOBILE_CP")
	if cp == "" {
		t.Skip("compile mobile JVM probe first")
	}
	now := time.Now()
	serviceCA, serviceKey := mobileP256CA(t, now, 1001)
	clientCA, clientKey := mobileP256CA(t, now, 1002)
	serverKey, e := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if e != nil {
		t.Fatal(e)
	}
	leaf := &x509.Certificate{SerialNumber: big.NewInt(1003), DNSNames: []string{"orbireach.test"}, NotBefore: now.Add(-time.Minute), NotAfter: now.Add(time.Hour), BasicConstraintsValid: true, KeyUsage: x509.KeyUsageDigitalSignature, ExtKeyUsage: []x509.ExtKeyUsage{x509.ExtKeyUsageServerAuth}}
	serverDER, e := x509.CreateCertificate(rand.Reader, leaf, serviceCA, &serverKey.PublicKey, serviceKey)
	if e != nil {
		t.Fatal(e)
	}
	server := tls.Certificate{Certificate: [][]byte{serverDER}, PrivateKey: serverKey}
	roots := x509.NewCertPool()
	roots.AddCert(clientCA)
	issuer, e := certificateissuer.New(clientCA, clientKey)
	if e != nil {
		t.Fatal(e)
	}
	tmp := t.TempDir()
	ledger, e := persistence.InitializeCertificateLedger(filepath.Join(tmp, "ledger"))
	if e != nil {
		t.Fatal(e)
	}
	registry, e := OpenIdentityRegistry(persistence.NewIdentityFile(filepath.Join(tmp, "identity.json")), time.Now)
	if e != nil {
		t.Fatal(e)
	}
	binder, e := NewProvisionedDirectoryBinder(registry, ledger, time.Now)
	if e != nil {
		t.Fatal(e)
	}
	root := filepath.Join(tmp, "server.der")
	if e = os.WriteFile(root, serviceCA.Raw, 0600); e != nil {
		t.Fatal(e)
	}
	csr, der := filepath.Join(tmp, "mobile.csr"), filepath.Join(tmp, "mobile.der")
	route := os.Getenv("ORBIREACH_LAN_TEST_IP")
	if route == "" {
		route = "127.0.0.1"
	}
	var lan identitytls.LANScope
	if route != "127.0.0.1" {
		ip, e := netip.ParseAddr(route)
		if e != nil || !ip.IsPrivate() || !ip.Is4() {
			t.Fatal("invalid test route")
		}
		lan, e = identitytls.NewLANScope(route, route+"/32")
		if e != nil {
			t.Fatal(e)
		}
	}
	l, e := net.ListenTCP("tcp4", &net.TCPAddr{IP: net.ParseIP(route)})
	if e != nil {
		t.Fatal(e)
	}
	defer l.Close()
	ctx, cancel := context.WithTimeout(context.Background(), 25*time.Second)
	defer cancel()
	l.SetDeadline(time.Now().Add(20 * time.Second))
	java := exec.CommandContext(ctx, "java", "-cp", cp, "MobileTransportProbe", csr, der, root, strings.Split(l.Addr().String(), ":")[1], route)
	var output bytes.Buffer
	java.Stdout = &output
	java.Stderr = &output
	if e = java.Start(); e != nil {
		t.Fatal(e)
	}
	done := make(chan error, 1)
	go func() { done <- java.Wait() }()
	var req domain.EnrollmentRequest
	// Use a portable Java-generated CSR rather than trusting test identity text.
	for i := 0; i < 200; i++ {
		raw, readErr := os.ReadFile(csr)
		if readErr == nil {
			req, e = domain.ParseEnrollmentRequest(raw)
			if e == nil {
				break
			}
		}
		time.Sleep(50 * time.Millisecond)
	}
	if req.Fingerprint == "" {
		t.Fatal("missing valid Java CSR", e)
	}
	cert, e := issuer.Issue(req.PublicKeyDER, time.Now())
	if e != nil {
		t.Fatal(e)
	}
	rec, e := domain.DescribeClientCertificate(cert)
	if e != nil {
		t.Fatal(e)
	}
	if e = ledger.RecordIssued(rec); e != nil {
		t.Fatal(e)
	}
	if e = os.WriteFile(der+".tmp", cert, 0600); e != nil {
		t.Fatal(e)
	}
	serverDone := make(chan error, 1)
	go func() {
		for i := 0; i < 2; i++ {
			c, e := l.AcceptTCP()
			if e != nil {
				serverDone <- e
				return
			}
			if route == "127.0.0.1" {
				e = identitytls.ServeProvisionedLoopbackStatus(ctx, c, server, roots, binder, 5*time.Second)
			} else {
				e = identitytls.ServeProvisionedLANStatus(ctx, c, server, roots, binder, 5*time.Second, lan)
			}
			if i == 0 && e == nil {
				serverDone <- domain.ErrUnauthorized
				return
			}
		}
		serverDone <- nil
	}()
	if e = os.Rename(der+".tmp", der); e != nil {
		t.Fatal(e)
	}
	if e = <-done; e != nil {
		t.Fatal(e, output.String())
	}
	t.Log(output.String())
	if e = <-serverDone; e != nil {
		t.Fatal(e)
	}
	count := 0
	rejected := false
	for _, line := range strings.Split(output.String(), "\n") {
		if strings.HasPrefix(line, "REJECTED ") {
			var r ports.DirectoryResponse
			if e = json.Unmarshal([]byte(strings.TrimSpace(strings.TrimPrefix(line, "REJECTED "))), &r); e != nil || r.Operation != "begin" || r.Result != "rejected" || !r.Valid(rec.IdentityID) {
				t.Fatal("unauthorized mobile pairing accepted", r, e)
			}
			rejected = true
		}
		if strings.HasPrefix(line, "DIRECTORY ") {
			var r ports.DirectoryResponse
			if e = json.Unmarshal([]byte(strings.TrimSpace(strings.TrimPrefix(line, "DIRECTORY "))), &r); e != nil || !r.Valid(rec.IdentityID) || r.Snapshot.View != nil || r.Snapshot.ReceiveEnabled {
				t.Fatal("bad mobile data", e)
			}
			count++
		}
	}
	if os.Getenv("ORBIREACH_TEST_CONSCRYPT") == "1" && !strings.Contains(output.String(), "PASS application-scoped provider ready") {
		t.Fatal("bundled provider test was not exercised")
	}
	if count != 2 || !rejected || !strings.Contains(output.String(), "PASS wrong service name denied") || !strings.Contains(output.String(), "PASS public route denied") || !registry.HasIdentity(rec.IdentityID) {
		t.Fatal("mobile interoperability incomplete")
	}
}

func mobileP256CA(t *testing.T, now time.Time, serial int64) (*x509.Certificate, *ecdsa.PrivateKey) {
	t.Helper()
	key, e := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if e != nil {
		t.Fatal(e)
	}
	tmpl := &x509.Certificate{SerialNumber: big.NewInt(serial), Subject: pkix.Name{CommonName: "mobile fixture root"}, NotBefore: now.Add(-time.Minute), NotAfter: now.Add(48 * time.Hour), IsCA: true, BasicConstraintsValid: true, KeyUsage: x509.KeyUsageCertSign, MaxPathLenZero: true}
	raw, e := x509.CreateCertificate(rand.Reader, tmpl, tmpl, &key.PublicKey, key)
	if e != nil {
		t.Fatal(e)
	}
	parsed, e := x509.ParseCertificate(raw)
	if e != nil {
		t.Fatal(e)
	}
	return parsed, key
}
