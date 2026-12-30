package certificateissuer

import (
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/x509"
	"crypto/x509/pkix"
	"math/big"
	"testing"
	"time"
	"universalremote/internal/domain"
)

func TestIssuerKeyAndValidityBoundaries(t *testing.T) {
	now := time.Now().UTC().Truncate(time.Second)
	key, e := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if e != nil {
		t.Fatal(e)
	}
	other, e := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if e != nil {
		t.Fatal(e)
	}
	tpl := &x509.Certificate{SerialNumber: big.NewInt(123), Subject: pkix.Name{CommonName: "disposable root"}, NotBefore: now.Add(-time.Minute), NotAfter: now.Add(72 * time.Hour), IsCA: true, BasicConstraintsValid: true, KeyUsage: x509.KeyUsageCertSign}
	der, e := x509.CreateCertificate(rand.Reader, tpl, tpl, &key.PublicKey, key)
	if e != nil {
		t.Fatal(e)
	}
	ca, e := x509.ParseCertificate(der)
	if e != nil {
		t.Fatal(e)
	}
	if _, e = New(ca, other); e == nil {
		t.Fatal("mismatched signer accepted")
	}
	i, e := New(ca, key)
	if e != nil {
		t.Fatal(e)
	}
	if _, e = i.Issue([]byte("invalid"), now); e == nil {
		t.Fatal("invalid key issued")
	}
	pub, e := x509.MarshalPKIXPublicKey(&other.PublicKey)
	if e != nil {
		t.Fatal(e)
	}
	leaf, e := i.Issue(pub, now)
	if e != nil {
		t.Fatal(e)
	}
	rec, e := domain.DescribeClientCertificate(leaf)
	if e != nil || rec.NotAfter.Sub(rec.NotBefore) != domain.CertificateLifetime {
		t.Fatal("certificate lifetime", rec, e)
	}
	c, e := x509.ParseCertificate(leaf)
	if e != nil || c.CheckSignatureFrom(ca) != nil || c.Subject.CommonName != "OrbiReach Device" {
		t.Fatal("unexpected certificate policy", e)
	}
	if _, e = i.Issue(pub, ca.NotAfter); e == nil {
		t.Fatal("expired CA issued certificate")
	}
}
