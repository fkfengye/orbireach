package identitytls

import (
	"context"
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/tls"
	"crypto/x509"
	"crypto/x509/pkix"
	"io"
	"math/big"
	"net"
	"testing"
	"time"
)

func testServiceCert(t *testing.T, name string, ips []net.IP, expired bool) ([]byte, tls.Certificate) {
	t.Helper()
	now := time.Now()
	k, e := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if e != nil {
		t.Fatal(e)
	}
	r := &x509.Certificate{SerialNumber: big.NewInt(1), Subject: pkix.Name{CommonName: "fixture root"}, NotBefore: now.Add(-time.Hour), NotAfter: now.Add(time.Hour), IsCA: true, BasicConstraintsValid: true, KeyUsage: x509.KeyUsageCertSign}
	root, e := x509.CreateCertificate(rand.Reader, r, r, &k.PublicKey, k)
	if e != nil {
		t.Fatal(e)
	}
	issuer, e := x509.ParseCertificate(root)
	if e != nil {
		t.Fatal(e)
	}
	sk, e := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if e != nil {
		t.Fatal(e)
	}
	leaf := &x509.Certificate{SerialNumber: big.NewInt(2), DNSNames: []string{name}, IPAddresses: ips, NotBefore: now.Add(-time.Minute), NotAfter: now.Add(time.Minute), KeyUsage: x509.KeyUsageDigitalSignature, ExtKeyUsage: []x509.ExtKeyUsage{x509.ExtKeyUsageServerAuth}, BasicConstraintsValid: true}
	if expired {
		leaf.NotBefore = now.Add(-2 * time.Hour)
		leaf.NotAfter = now.Add(-time.Minute)
	}
	der, e := x509.CreateCertificate(rand.Reader, leaf, issuer, &sk.PublicKey, k)
	if e != nil {
		t.Fatal(e)
	}
	return root, tls.Certificate{Certificate: [][]byte{der}, PrivateKey: sk}
}

func TestServiceTrustUsesConfiguredIdentityNotRoute(t *testing.T) {
	root, cert := testServiceCert(t, "orbireach.test", nil, false)
	foreign, _ := testServiceCert(t, "orbireach.test", nil, false)
	expiredRoot, expiredCert := testServiceCert(t, "orbireach.test", nil, true)
	ipRoot, ipCert := testServiceCert(t, "elsewhere.test", []net.IP{net.IPv4(127, 0, 0, 1)}, false)
	for _, v := range []struct {
		name, expected, status string
		root                   []byte
		cert                   tls.Certificate
	}{
		{"named service", "orbireach.test", "verified", root, cert},
		{"same identity alternate route", "orbireach.test", "verified", root, cert},
		{"wrong service name", "wrong.test", "identity-rejected", root, cert},
		{"raw IP is not DNS identity", "127.0.0.1", "identity-rejected", root, cert},
		{"wrong issuer", "orbireach.test", "identity-rejected", foreign, cert},
		{"expired leaf", "orbireach.test", "identity-rejected", expiredRoot, expiredCert},
		{"explicit IP SAN", "127.0.0.1", "verified", ipRoot, ipCert},
	} {
		t.Run(v.name, func(t *testing.T) {
			l, e := net.ListenTCP("tcp4", &net.TCPAddr{IP: net.IPv4(127, 0, 0, 1)})
			if e != nil {
				t.Fatal(e)
			}
			defer l.Close()
			l.SetDeadline(time.Now().Add(4 * time.Second))
			done := make(chan error, 1)
			go func() {
				raw, e := l.AcceptTCP()
				if e != nil {
					done <- e
					return
				}
				defer raw.Close()
				raw.SetDeadline(time.Now().Add(4 * time.Second))
				conn := tls.Server(raw, &tls.Config{Certificates: []tls.Certificate{v.cert}, ClientAuth: tls.RequestClientCert, MinVersion: tls.VersionTLS12})
				if e = conn.Handshake(); e != nil {
					done <- e
					return
				}
				if len(conn.ConnectionState().PeerCertificates) != 0 {
					done <- io.ErrUnexpectedEOF
					return
				}
				var b [1]byte
				n, e := conn.Read(b[:])
				if n != 0 || e != io.EOF {
					done <- io.ErrUnexpectedEOF
					return
				}
				done <- nil
			}()
			profile := ServiceTrustProfile{Route: "127.0.0.1", Port: l.Addr().(*net.TCPAddr).Port, ServiceName: v.expected, RootDER: v.root}
			result := VerifyServiceTrust(context.Background(), profile)
			if result.Status != v.status {
				t.Fatal(result)
			}
			e = <-done
			if v.status == "verified" {
				if e != nil || result.ServiceName != v.expected || result.LeafDigest == "" || result.Protocol == "" {
					t.Fatal(result, e)
				}
			} else if result.LeafDigest != "" {
				t.Fatal("unverified fingerprint returned", result)
			}
		})
	}
}
func TestServiceTrustRejectsInvalidProfilesBeforeDial(t *testing.T) {
	root, _ := testServiceCert(t, "orbireach.test", nil, false)
	for _, p := range []ServiceTrustProfile{
		{Route: "8.8.8.8", Port: 443, ServiceName: "orbireach.test", RootDER: root},
		{Route: "localhost", Port: 443, ServiceName: "orbireach.test", RootDER: root},
		{Route: "127.0.0.1", Port: 0, ServiceName: "orbireach.test", RootDER: root},
		{Route: "127.0.0.1", Port: 443, ServiceName: "https://orbireach.test", RootDER: root},
		{Route: "127.0.0.1", Port: 443, ServiceName: "*.test", RootDER: root},
		{Route: "127.0.0.1", Port: 443, ServiceName: "orbireach.test", RootDER: []byte("invalid")},
	} {
		if r := VerifyServiceTrust(context.Background(), p); r.Status != "invalid-profile" {
			t.Fatal(r)
		}
	}
	l, e := net.ListenTCP("tcp4", &net.TCPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if e != nil {
		t.Fatal(e)
	}
	port := l.Addr().(*net.TCPAddr).Port
	l.Close()
	if r := VerifyServiceTrust(context.Background(), ServiceTrustProfile{Route: "127.0.0.1", Port: port, ServiceName: "orbireach.test", RootDER: root}); r.Status != "unreachable" {
		t.Fatal(r)
	}
}
