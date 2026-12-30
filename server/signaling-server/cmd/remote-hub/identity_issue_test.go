package main

import (
	"bytes"
	"context"
	"crypto/rand"
	"crypto/x509"
	"crypto/x509/pkix"
	"encoding/json"
	"encoding/pem"
	"io"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"testing"
	"time"
	"universalremote/internal/domain"
)

func issueThroughEntryPoint(t *testing.T, config string, req offlineIssueRequest, out io.Writer) error {
	t.Helper()
	exe := os.Getenv("ORBIREACH_DEPLOYMENT_EXE")
	if exe == "" {
		return runOfflineIdentityIssue(config, req, out)
	}
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()
	command := exec.CommandContext(ctx, exe, "-identity-config", config, "-identity-action", "issue",
		"-identity-csr", req.CSRPath, "-identity-request-digest", req.RequestDigest,
		"-identity-fingerprint", req.Fingerprint, "-identity-issuer-key", req.IssuerKeyPath, "-identity-output", req.OutputPath)
	command.Stdout = out
	command.Stderr = out
	return command.Run()
}

func TestOfflineIdentityIssueRequiresExactApprovalAndSigner(t *testing.T) {
	config, cfg, _, deviceKey := fixtureDeployment(t)
	// 测试根与私钥均为一次性夹具，签发私钥不放入部署目录。
	ca, signingKey := fixtureCA(t, 4)
	putFile(t, filepath.Join(filepath.Dir(config), "client-root.der"), ca.Raw)
	cfg.ClientRootDigest = domain.CertificateDigest(ca.Raw)
	raw, _ := json.Marshal(cfg)
	putFile(t, config, raw)
	d, err := loadDeployment(config)
	if err != nil {
		t.Fatal(err)
	}
	if err = d.initialize(); err != nil {
		t.Fatal(err)
	}

	isolated := t.TempDir()
	csr, err := x509.CreateCertificateRequest(rand.Reader, &x509.CertificateRequest{
		Subject:            pkix.Name{CommonName: "OrbiReach Device Enrollment"},
		SignatureAlgorithm: x509.ECDSAWithSHA256,
	}, deviceKey)
	if err != nil {
		t.Fatal(err)
	}
	req, err := domain.ParseEnrollmentRequest(csr)
	if err != nil {
		t.Fatal(err)
	}
	requestPath := filepath.Join(isolated, "phone.csr")
	putFile(t, requestPath, csr)
	rawKey, err := x509.MarshalPKCS8PrivateKey(signingKey)
	if err != nil {
		t.Fatal(err)
	}
	keyPath := filepath.Join(isolated, "issuer.pem")
	putFile(t, keyPath, pem.EncodeToMemory(&pem.Block{Type: "PRIVATE KEY", Bytes: rawKey}))
	outputPath := filepath.Join(isolated, "phone.der")
	approved := offlineIssueRequest{CSRPath: requestPath, IssuerKeyPath: keyPath, OutputPath: outputPath, RequestDigest: domain.CertificateDigest(csr), Fingerprint: req.Fingerprint}

	bad := approved
	bad.RequestDigest = strings.Repeat("f", 64)
	if err = issueThroughEntryPoint(t, config, bad, &bytes.Buffer{}); err == nil {
		t.Fatal("mismatched CSR approved")
	}
	if _, err = os.Stat(outputPath); !os.IsNotExist(err) {
		t.Fatal("unapproved output created", err)
	}
	bad = approved
	bad.Fingerprint = strings.Repeat("e", 64)
	if err = issueThroughEntryPoint(t, config, bad, &bytes.Buffer{}); err == nil {
		t.Fatal("mismatched identity approved")
	}
	bad = approved
	bad.IssuerKeyPath = filepath.Join(filepath.Dir(config), "server-key.pem")
	if err = issueThroughEntryPoint(t, config, bad, &bytes.Buffer{}); err == nil {
		t.Fatal("runtime or wrong issuer key accepted")
	}

	// 独立目录中错误的签发私钥同样必须被拒绝，不能仅凭路径判断。
	wrongKey, err := x509.MarshalPKCS8PrivateKey(deviceKey)
	if err != nil {
		t.Fatal(err)
	}
	wrongPath := filepath.Join(isolated, "wrong-issuer.pem")
	putFile(t, wrongPath, pem.EncodeToMemory(&pem.Block{Type: "PRIVATE KEY", Bytes: wrongKey}))
	bad = approved
	bad.IssuerKeyPath = wrongPath
	if err = issueThroughEntryPoint(t, config, bad, &bytes.Buffer{}); err == nil {
		t.Fatal("wrong private key accepted")
	}

	var receipt bytes.Buffer
	if err = issueThroughEntryPoint(t, config, approved, &receipt); err != nil {
		t.Fatal(err)
	}
	certificate, err := os.ReadFile(outputPath)
	if err != nil {
		t.Fatal(err)
	}
	rec, err := domain.DescribeClientCertificate(certificate)
	if err != nil || rec.IdentityID != req.Fingerprint || !rec.ValidAt(time.Now()) {
		t.Fatal("incorrect issued certificate", err)
	}
	record, revoked, err := func() (domain.CertificateRecord, bool, error) {
		d, err := loadDeployment(config)
		if err != nil {
			return domain.CertificateRecord{}, false, err
		}
		ledger, _, err := d.openState()
		if err != nil {
			return domain.CertificateRecord{}, false, err
		}
		return ledger.Lookup(rec.CertificateID)
	}()
	if err != nil || revoked || record != rec {
		t.Fatal("issued certificate was not durably recorded", err)
	}
	if err = issueThroughEntryPoint(t, config, approved, &bytes.Buffer{}); err == nil {
		t.Fatal("existing certificate overwritten")
	}
	unchanged, _ := os.ReadFile(outputPath)
	if !bytes.Equal(certificate, unchanged) {
		t.Fatal("certificate output changed")
	}
}
