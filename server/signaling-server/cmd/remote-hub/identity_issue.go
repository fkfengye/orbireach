package main

import (
	"bytes"
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/x509"
	"encoding/pem"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"strings"
	"time"
	"universalremote/internal/adapters/certificateissuer"
	"universalremote/internal/application"
	"universalremote/internal/domain"
)

// offlineIssueRequest 仅用于明确授权、前台离线的签发操作。
// 签发私钥不进入部署目录，serve 模式不得接收这些参数。
type offlineIssueRequest struct {
	CSRPath       string
	IssuerKeyPath string
	OutputPath    string
	RequestDigest string
	Fingerprint   string
}

func (r offlineIssueRequest) verifiedCSR() ([]byte, error) {
	if r.CSRPath == "" || r.IssuerKeyPath == "" || r.OutputPath == "" ||
		!domain.ValidCertificateDigest(r.RequestDigest) || !domain.ValidCertificateDigest(r.Fingerprint) {
		return nil, domain.ErrInvalid
	}
	if _, err := os.Lstat(r.OutputPath); !os.IsNotExist(err) {
		return nil, fmt.Errorf("certificate output already exists or is unavailable")
	}
	csr, err := boundedFile(r.CSRPath, 4096)
	if err != nil {
		return nil, err
	}
	request, err := domain.ParseEnrollmentRequest(csr)
	if err != nil || request.Fingerprint != r.Fingerprint || domain.CertificateDigest(csr) != r.RequestDigest {
		return nil, domain.ErrUnauthorized
	}
	return csr, nil
}

func outsideDeploymentPath(dir, keyPath string) (string, error) {
	root, err := filepath.EvalSymlinks(dir)
	if err != nil {
		return "", err
	}
	root, err = filepath.Abs(root)
	if err != nil {
		return "", err
	}
	resolved, err := filepath.EvalSymlinks(keyPath)
	if err != nil {
		return "", err
	}
	resolved, err = filepath.Abs(resolved)
	if err != nil {
		return "", err
	}
	relative, err := filepath.Rel(root, resolved)
	if err != nil {
		return "", fmt.Errorf("issuer location cannot be validated: %w", err)
	}
	if relative == "." || (relative != ".." && !strings.HasPrefix(relative, ".."+string(filepath.Separator))) {
		return "", fmt.Errorf("issuer key must be outside the runtime deployment")
	}
	return resolved, nil
}

func (d *identityDeployment) offlineIssuer(keyPath string) (*certificateissuer.Issuer, error) {
	path, err := outsideDeploymentPath(d.dir, keyPath)
	if err != nil {
		return nil, err
	}
	rawRoot, err := boundedFile(filepath.Join(d.dir, "client-root.der"), 8192)
	if err != nil {
		return nil, err
	}
	if domain.CertificateDigest(rawRoot) != d.cfg.ClientRootDigest {
		return nil, domain.ErrUnauthorized
	}
	root, err := x509.ParseCertificate(rawRoot)
	if err != nil {
		return nil, err
	}

	// 此路径只由本地管理员提供，真实验收前必须核验私有目录 ACL。
	// 不生成、不复制、不打印签发密钥，且只接受明确的 PKCS#8 P-256 密钥。
	raw, err := boundedFile(path, 32768)
	if err != nil {
		return nil, err
	}
	defer clear(raw)
	block, rest := pem.Decode(raw)
	if block == nil || block.Type != "PRIVATE KEY" || len(bytes.TrimSpace(rest)) != 0 {
		return nil, domain.ErrInvalid
	}
	defer clear(block.Bytes)
	parsed, err := x509.ParsePKCS8PrivateKey(block.Bytes)
	if err != nil {
		return nil, domain.ErrInvalid
	}
	key, ok := parsed.(*ecdsa.PrivateKey)
	if !ok || key.Curve != elliptic.P256() {
		return nil, domain.ErrInvalid
	}
	return certificateissuer.New(root, key)
}

func (d *identityDeployment) issueVerifiedCSR(csr []byte, request offlineIssueRequest) ([]byte, error) {
	issuer, err := d.offlineIssuer(request.IssuerKeyPath)
	if err != nil {
		return nil, err
	}
	ledger, _, err := d.openState()
	if err != nil {
		return nil, err
	}
	coordinator := application.NewLocalEnrollmentCoordinator(issuer, ledger, time.Now)
	proposal, err := coordinator.Begin(csr)
	if err != nil {
		return nil, err
	}
	if proposal.RequestDigest != request.RequestDigest || proposal.IdentityID != request.Fingerprint {
		return nil, domain.ErrUnauthorized
	}
	return coordinator.Decide(proposal, true)
}

func writePublicCertificate(path string, certificate []byte) (err error) {
	f, err := os.OpenFile(path, os.O_CREATE|os.O_EXCL|os.O_WRONLY, 0600)
	if err != nil {
		return err
	}
	defer func() {
		if closeErr := f.Close(); err == nil {
			err = closeErr
		}
	}()
	if _, err = f.Write(certificate); err != nil {
		return err
	}
	return f.Sync()
}

// runOfflineIdentityIssue 在持有独占部署锁时校验公开申请、一次性
// 批准并记录签发结果；不创建监听器，也不返回私钥。
func runOfflineIdentityIssue(config string, request offlineIssueRequest, out io.Writer) (err error) {
	csr, err := request.verifiedCSR()
	if err != nil {
		return err
	}
	d, err := loadDeployment(config)
	if err != nil {
		return err
	}
	unlock, err := d.lock()
	if err != nil {
		return err
	}
	defer func() {
		if e := unlock(); err == nil {
			err = e
		}
	}()
	certificate, err := d.issueVerifiedCSR(csr, request)
	if err != nil {
		return err
	}
	record, err := domain.DescribeClientCertificate(certificate)
	if err != nil {
		return err
	}
	if err = writePublicCertificate(request.OutputPath, certificate); err != nil {
		return fmt.Errorf("certificate recorded but output failed; revoke certificate %s before retrying: %w", record.CertificateID, err)
	}
	_, err = fmt.Fprintf(out, "identity deployment issue complete | certificate SHA256 %s | identity SHA256 %s\n", record.CertificateID, record.IdentityID)
	return err
}
