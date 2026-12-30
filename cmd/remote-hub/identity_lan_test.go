package main

import (
	"bytes"
	"context"
	"encoding/json"
	"net"
	"net/netip"
	"os"
	"path/filepath"
	"testing"
	"time"
	"universalremote/internal/adapters/identitytls"
	"universalremote/internal/domain"
	"universalremote/internal/ports"
)

func TestLANDeploymentConfigExplicitScope(t *testing.T) {
	_, cfg, _, _ := fixtureDeployment(t)
	cfg.Version = 2
	cfg.Listen = "192.168.20.10:8788"
	cfg.AllowedNetwork = "192.168.20.0/24"
	raw, _ := json.Marshal(cfg)
	if _, e := parseDeploymentConfig(raw); e != nil {
		t.Fatal(e)
	}
	for _, bad := range []struct{ address, network string }{
		{"0.0.0.0:8788", "192.168.20.0/24"},
		{"8.8.8.8:8788", "8.8.8.0/24"},
		{"192.168.20.10:8788", "192.168.21.0/24"},
		{"192.168.20.10:8788", "192.168.20.10/24"},
		{"10.10.20.10:8788", "10.0.0.0/8"},
		{"192.168.20.10:8788", "0.0.0.0/0"},
		{"127.0.0.1:8788", "127.0.0.0/24"},
		{"192.168.20.10:8788", ""},
	} {
		c := cfg
		c.Listen = bad.address
		c.AllowedNetwork = bad.network
		raw, _ = json.Marshal(c)
		if _, e := parseDeploymentConfig(raw); e == nil {
			t.Fatal("unsafe scope accepted", bad)
		}
	}
	cfg.Version = 1
	raw, _ = json.Marshal(cfg)
	if _, e := parseDeploymentConfig(raw); e == nil {
		t.Fatal("old loopback config accepted private address")
	}
}
func TestLANPrivateInterfaceFixture(t *testing.T) {
	// Opt in only to an explicit private IP belonging to this computer. /32
	// admits no other source even before mTLS. No interface or firewall changes.
	ip := os.Getenv("ORBIREACH_LAN_TEST_IP")
	if ip == "" {
		t.Skip("requires explicitly chosen local private IPv4")
	}
	addr, e := netip.ParseAddr(ip)
	if e != nil || !addr.Is4() || !addr.IsPrivate() {
		t.Fatal("invalid local interface fixture")
	}
	path, cfg, der, key := fixtureDeployment(t)
	cfg.Version = 2
	cfg.Listen = net.JoinHostPort(ip, "0")
	cfg.AllowedNetwork = ip + "/32"
	raw, _ := json.Marshal(cfg)
	putFile(t, path, raw)
	d, e := loadDeployment(path)
	if e != nil {
		t.Fatal(e)
	}
	unlock, e := d.lock()
	if e != nil {
		t.Fatal(e)
	}
	defer unlock()
	if e = d.initialize(); e != nil {
		t.Fatal(e)
	}
	rec, e := domain.DescribeClientCertificate(der)
	if e != nil {
		t.Fatal(e)
	}
	if e = d.admit(der, rec.CertificateID, rec.IdentityID); e != nil {
		t.Fatal(e)
	}
	b, e := d.binder()
	if e != nil {
		t.Fatal(e)
	}
	l, e := net.ListenTCP("tcp4", &net.TCPAddr{IP: net.ParseIP(ip)})
	if e != nil {
		t.Fatal(e)
	}
	ctx, cancel := context.WithTimeout(context.Background(), 8*time.Second)
	defer cancel()
	done := make(chan error, 1)
	go func() { done <- d.serve(ctx, l, b) }()
	root, e := os.ReadFile(filepath.Join(filepath.Dir(path), "server-root.der"))
	if e != nil {
		t.Fatal(e)
	}
	profile := identitytls.ServiceTrustProfile{Route: ip, Port: l.Addr().(*net.TCPAddr).Port, ServiceName: cfg.ServiceName, RootDER: root}
	count := 0
	e = identitytls.MaintainPrivateDirectory(ctx, profile, der, func() (identitytls.StatusSigner, error) { return fixtureSigner{key}, nil }, func() ports.DirectoryCommand { return ports.DirectoryCommand{Op: "list"} }, func(r identitytls.AuthenticatedStatusReceipt, res ports.DirectoryResponse) error {
		if r.Protocol != "TLS 1.3" || res.Snapshot.SelfFingerprint != rec.IdentityID {
			t.Fatal("bad receipt")
		}
		count++
		if count == 2 {
			cancel()
		}
		return nil
	})
	cancel()
	<-done
	if count != 2 {
		t.Fatal("private network fixture failed", count, e)
	}
}

func TestLANExportMobilePublicProfile(t *testing.T) {
	path, cfg, der, _ := fixtureDeployment(t)
	cfg.Version = 2
	cfg.Listen = "192.168.11.5:8788"
	cfg.AllowedNetwork = "192.168.11.0/24"
	raw, _ := json.Marshal(cfg)
	putFile(t, path, raw)
	d, e := loadDeployment(path)
	if e != nil {
		t.Fatal(e)
	}
	if e = d.initialize(); e != nil {
		t.Fatal(e)
	}
	rec, e := domain.DescribeClientCertificate(der)
	if e != nil {
		t.Fatal(e)
	}
	var out bytes.Buffer
	if e = d.exportMobileProfile(der, rec.CertificateID, rec.IdentityID, &out); e == nil {
		t.Fatal("unadmitted profile exported")
	}
	if e = d.admit(der, rec.CertificateID, rec.IdentityID); e != nil {
		t.Fatal(e)
	}
	if e = d.exportMobileProfile(der, rec.CertificateID, rec.IdentityID, &out); e != nil {
		t.Fatal(e)
	}
	var p map[string]any
	if e = json.Unmarshal(out.Bytes(), &p); e != nil || len(p) != 9 || p["fingerprint"] != rec.IdentityID || p["route"] != "192.168.11.5" || p["rootDigest"] != cfg.ServiceRootDigest {
		t.Fatal(p, e)
	}
	if e = d.revoke(rec.CertificateID); e != nil {
		t.Fatal(e)
	}
	if e = d.exportMobileProfile(der, rec.CertificateID, rec.IdentityID, &out); e == nil {
		t.Fatal("revoked profile exported")
	}
}
