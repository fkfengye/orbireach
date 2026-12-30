package main

import (
	"context"
	"crypto"
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/x509"
	"crypto/x509/pkix"
	"encoding/json"
	"encoding/pem"
	"io"
	"math/big"
	"net"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"testing"
	"time"
	"universalremote/internal/adapters/certificateissuer"
	"universalremote/internal/adapters/identitytls"
	"universalremote/internal/domain"
)

func fixtureCA(t *testing.T, serial int64) (*x509.Certificate, *ecdsa.PrivateKey) {
	t.Helper()
	k, err := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	now := time.Now()
	c := &x509.Certificate{SerialNumber: big.NewInt(serial), Subject: pkix.Name{CommonName: "test root"}, NotBefore: now.Add(-time.Hour), NotAfter: now.Add(48 * time.Hour), BasicConstraintsValid: true, IsCA: true, KeyUsage: x509.KeyUsageCertSign, MaxPathLenZero: true}
	raw, err := x509.CreateCertificate(rand.Reader, c, c, &k.PublicKey, k)
	if err != nil {
		t.Fatal(err)
	}
	parsed, err := x509.ParseCertificate(raw)
	if err != nil {
		t.Fatal(err)
	}
	return parsed, k
}
func putFile(t *testing.T, name string, raw []byte) {
	t.Helper()
	if err := os.WriteFile(name, raw, 0600); err != nil {
		t.Fatal(err)
	}
}
func fixtureDeployment(t *testing.T) (string, deploymentConfig, []byte, *ecdsa.PrivateKey) {
	t.Helper()
	dir := t.TempDir()
	serverCA, serverCAKey := fixtureCA(t, 1)
	clientCA, clientCAKey := fixtureCA(t, 2)
	serverKey, err := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	now := time.Now()
	leaf := &x509.Certificate{SerialNumber: big.NewInt(3), DNSNames: []string{"orbireach.test"}, NotBefore: now.Add(-time.Minute), NotAfter: now.Add(time.Hour), BasicConstraintsValid: true, KeyUsage: x509.KeyUsageDigitalSignature, ExtKeyUsage: []x509.ExtKeyUsage{x509.ExtKeyUsageServerAuth}}
	der, err := x509.CreateCertificate(rand.Reader, leaf, serverCA, &serverKey.PublicKey, serverCAKey)
	if err != nil {
		t.Fatal(err)
	}
	key, err := x509.MarshalPKCS8PrivateKey(serverKey)
	if err != nil {
		t.Fatal(err)
	}
	putFile(t, filepath.Join(dir, "server-root.der"), serverCA.Raw)
	putFile(t, filepath.Join(dir, "client-root.der"), clientCA.Raw)
	putFile(t, filepath.Join(dir, "server-cert.pem"), pem.EncodeToMemory(&pem.Block{Type: "CERTIFICATE", Bytes: der}))
	putFile(t, filepath.Join(dir, "server-key.pem"), pem.EncodeToMemory(&pem.Block{Type: "PRIVATE KEY", Bytes: key}))
	cfg := deploymentConfig{Version: 1, Listen: "127.0.0.1:0", ServiceName: "orbireach.test", ServiceRootDigest: domain.CertificateDigest(serverCA.Raw), ClientRootDigest: domain.CertificateDigest(clientCA.Raw)}
	path := filepath.Join(dir, "deployment.local.json")
	raw, _ := json.Marshal(cfg)
	putFile(t, path, raw)
	issuer, err := certificateissuer.New(clientCA, clientCAKey)
	if err != nil {
		t.Fatal(err)
	}
	clientKey, err := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	spki, err := x509.MarshalPKIXPublicKey(&clientKey.PublicKey)
	if err != nil {
		t.Fatal(err)
	}
	clientDER, err := issuer.Issue(spki, time.Now())
	if err != nil {
		t.Fatal(err)
	}
	return path, cfg, clientDER, clientKey
}

type fixtureSigner struct{ *ecdsa.PrivateKey }

func (s fixtureSigner) Public() crypto.PublicKey { return &s.PrivateKey.PublicKey }
func (s fixtureSigner) Sign(r io.Reader, d []byte, o crypto.SignerOpts) ([]byte, error) {
	return s.PrivateKey.Sign(r, d, o)
}
func (s fixtureSigner) Close() error { return nil }

func TestDeploymentRestartAdmission(t *testing.T) {
	path, cfg, der, key := fixtureDeployment(t)
	d, err := loadDeployment(path)
	if err != nil {
		t.Fatal(err)
	}
	closeLock, err := d.lock()
	if err != nil {
		t.Fatal(err)
	}
	if _, err = d.lock(); err == nil {
		t.Fatal("concurrent writer permitted")
	}
	if err = d.initialize(); err != nil {
		t.Fatal(err)
	}
	if err = d.initialize(); err == nil {
		t.Fatal("state overwritten")
	}
	rec, err := domain.DescribeClientCertificate(der)
	if err != nil {
		t.Fatal(err)
	}
	if err = d.admit(der, rec.CertificateID, "wrong"); err == nil {
		t.Fatal("wrong fingerprint")
	}
	connect := func(want bool) {
		t.Helper()
		b, err := d.binder()
		if err != nil {
			t.Fatal(err)
		}
		l, err := net.ListenTCP("tcp", &net.TCPAddr{IP: net.IPv4(127, 0, 0, 1)})
		if err != nil {
			t.Fatal(err)
		}
		ctx, cancel := context.WithCancel(context.Background())
		done := make(chan error, 1)
		go func() { done <- d.serve(ctx, l, b) }()
		root, err := os.ReadFile(filepath.Join(filepath.Dir(path), "server-root.der"))
		if err != nil {
			t.Fatal(err)
		}
		r, err := identitytls.AuthenticateLoopbackStatus(context.Background(), identitytls.ServiceTrustProfile{Route: "127.0.0.1", Port: l.Addr().(*net.TCPAddr).Port, ServiceName: cfg.ServiceName, RootDER: root}, der, func() (identitytls.StatusSigner, error) { return fixtureSigner{key}, nil })
		cancel()
		l.Close()
		if e := <-done; e != nil {
			t.Fatal(e)
		}
		if (err == nil) != want || (want && r.Protocol != "TLS 1.3") {
			t.Fatalf("want %v, receipt %+v err %v", want, r, err)
		}
	}
	connect(false)
	if err = d.admit(der, rec.CertificateID, rec.IdentityID); err != nil {
		t.Fatal(err)
	}
	connect(true)
	if err = closeLock(); err != nil {
		t.Fatal(err)
	}
	d, err = loadDeployment(path)
	if err != nil {
		t.Fatal(err)
	}
	closeLock, err = d.lock()
	if err != nil {
		t.Fatal(err)
	}
	defer closeLock()
	connect(true)
	_, registry, e := d.openState()
	if e != nil || !registry.HasIdentity(rec.IdentityID) {
		t.Fatal("durable identity lost", e)
	}
	if err = d.revoke(rec.CertificateID); err != nil {
		t.Fatal(err)
	}
	connect(false)
	if err = d.admit(der, rec.CertificateID, rec.IdentityID); err == nil {
		t.Fatal("revoked admission recreated")
	}
}

func TestDeploymentRejectsMisconfiguration(t *testing.T) {
	path, cfg, _, _ := fixtureDeployment(t)
	for _, change := range []func(*deploymentConfig){
		func(c *deploymentConfig) { c.Listen = "0.0.0.0:8788" },
		func(c *deploymentConfig) { c.ServiceName = "wrong.test" },
		func(c *deploymentConfig) { c.ClientRootDigest = c.ServiceRootDigest },
		func(c *deploymentConfig) { c.Version = 2 },
	} {
		bad := cfg
		change(&bad)
		raw, _ := json.Marshal(bad)
		putFile(t, path, raw)
		if _, err := loadDeployment(path); err == nil {
			t.Fatal("invalid configuration accepted", bad)
		}
	}
	raw, _ := json.Marshal(cfg)
	putFile(t, path, raw)
	d, err := loadDeployment(path)
	if err != nil {
		t.Fatal(err)
	}
	if _, err = d.binder(); err == nil {
		t.Fatal("missing state created implicitly")
	}
	if err = d.initialize(); err != nil {
		t.Fatal(err)
	}
	if err = os.Remove(filepath.Join(filepath.Dir(path), "state", "identity.json")); err != nil {
		t.Fatal(err)
	}
	if _, err = d.binder(); err == nil {
		t.Fatal("missing identity catalog accepted")
	}
	putFile(t, path, append([]byte(`{"version":1,`), raw[1:]...))
	if _, err = loadDeployment(path); err == nil {
		t.Fatal("duplicate fields accepted")
	}
}

// Optional acceptance through the actual packaged executable, using only
// generated public certificate fixtures and local state in t.TempDir.
func TestPackagedIdentityDeploymentCLI(t *testing.T) {
	exe := os.Getenv("ORBIREACH_DEPLOYMENT_EXE")
	if exe == "" {
		t.Skip("set ORBIREACH_DEPLOYMENT_EXE to packaged hub")
	}
	path, _, der, _ := fixtureDeployment(t)
	certPath := filepath.Join(filepath.Dir(path), "device.der")
	putFile(t, certPath, der)
	rec, e := domain.DescribeClientCertificate(der)
	if e != nil {
		t.Fatal(e)
	}
	call := func(want bool, args ...string) {
		t.Helper()
		ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
		defer cancel()
		p := exec.CommandContext(ctx, exe, append([]string{"-identity-config", path}, args...)...)
		output, e := p.CombinedOutput()
		if (e == nil) != want || (want && !strings.Contains(string(output), "complete")) {
			t.Fatalf("want success=%v args=%v output=%s err=%v", want, args, output, e)
		}
		if strings.Contains(string(output), "Temporary owner enrollment key") {
			t.Fatal("legacy fallback")
		}
	}
	call(false, "-identity-config=", "-identity-action=")
	call(false, "-identity-action", "check")
	call(false, "-identity-action", "init", "-listen", "127.0.0.1:0")
	call(false, "-identity-action", "serve", "-identity-issuer-key", "not-a-runtime-key")
	call(false, "-identity-action", "issue", "-identity-cert", certPath)
	call(true, "-identity-action", "init")
	call(true, "-identity-action", "check")
	call(false, "-identity-action", "init")
	call(false, "-identity-action", "admit", "-identity-cert", certPath, "-identity-digest", rec.CertificateID, "-identity-fingerprint", strings.Repeat("0", 64))
	call(true, "-identity-action", "admit", "-identity-cert", certPath, "-identity-digest", rec.CertificateID, "-identity-fingerprint", rec.IdentityID)
	call(true, "-identity-action", "revoke", "-identity-digest", rec.CertificateID)
	call(false, "-identity-action", "admit", "-identity-cert", certPath, "-identity-digest", rec.CertificateID, "-identity-fingerprint", rec.IdentityID)
	call(true, "-identity-action", "check")
}
