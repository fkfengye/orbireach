package main

import (
	"bytes"
	"context"
	"crypto/tls"
	"crypto/x509"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net"
	"net/netip"
	"os"
	"path/filepath"
	"strconv"
	"sync"
	"time"
	"universalremote/internal/adapters/identitytls"
	"universalremote/internal/adapters/persistence"
	"universalremote/internal/application"
	"universalremote/internal/domain"
	"universalremote/internal/ports"
)

// Explicit, local-only deployment composition. The CA signing keys are never
// required here. No automatic CA generation, legacy fallback or remote API.
type deploymentConfig struct {
	Version           int    `json:"version"`
	Listen            string `json:"listen"`
	ServiceName       string `json:"serviceName"`
	ServiceRootDigest string `json:"serviceRootDigest"`
	ClientRootDigest  string `json:"clientRootDigest"`
	AllowedNetwork    string `json:"allowedNetwork,omitempty"`
}
type identityDeployment struct {
	cfg          deploymentConfig
	dir          string
	server       tls.Certificate
	roots        *x509.CertPool
	serviceUntil time.Time
}

func boundedFile(path string, limit int64) ([]byte, error) {
	info, e := os.Lstat(path)
	if e != nil {
		return nil, e
	}
	if !info.Mode().IsRegular() || info.Size() <= 0 || info.Size() > limit {
		return nil, domain.ErrInvalid
	}
	f, e := os.Open(path)
	if e != nil {
		return nil, e
	}
	defer f.Close()
	raw, e := io.ReadAll(io.LimitReader(f, limit+1))
	if e != nil || len(raw) == 0 || int64(len(raw)) > limit {
		return nil, domain.ErrInvalid
	}
	return raw, nil
}

func parseDeploymentConfig(raw []byte) (deploymentConfig, error) {
	var cfg deploymentConfig
	dec := json.NewDecoder(bytes.NewReader(raw))
	token, e := dec.Token()
	if e != nil || token != json.Delim('{') {
		return cfg, domain.ErrInvalid
	}
	seen := map[string]bool{}
	fields := map[string]any{"version": &cfg.Version, "listen": &cfg.Listen, "serviceName": &cfg.ServiceName, "serviceRootDigest": &cfg.ServiceRootDigest, "clientRootDigest": &cfg.ClientRootDigest, "allowedNetwork": &cfg.AllowedNetwork}
	for dec.More() {
		k, e := dec.Token()
		name, ok := k.(string)
		target, known := fields[name]
		if e != nil || !ok || !known || seen[name] {
			return cfg, domain.ErrInvalid
		}
		seen[name] = true
		// null is rejected by checking the final required value below.
		if e = dec.Decode(target); e != nil {
			return cfg, domain.ErrInvalid
		}
	}
	if token, e = dec.Token(); e != nil || token != json.Delim('}') {
		return cfg, domain.ErrInvalid
	}
	if _, e = dec.Token(); e != io.EOF || !seen["version"] || !seen["listen"] || !seen["serviceName"] || !seen["serviceRootDigest"] || !seen["clientRootDigest"] {
		return cfg, domain.ErrInvalid
	}
	host, port, e := net.SplitHostPort(cfg.Listen)
	addr, addrErr := netip.ParseAddr(host)
	p, portErr := strconv.Atoi(port)
	if e != nil || addrErr != nil || addr.Zone() != "" || portErr != nil || p < 0 || p > 65535 || strconv.Itoa(p) != port ||
		!domain.ValidCertificateDigest(cfg.ServiceRootDigest) || !domain.ValidCertificateDigest(cfg.ClientRootDigest) || cfg.ServiceRootDigest == cfg.ClientRootDigest || cfg.ServiceName == "" {
		return cfg, domain.ErrInvalid
	}
	switch cfg.Version {
	case 1:
		if !addr.IsLoopback() || seen["allowedNetwork"] {
			return cfg, domain.ErrInvalid
		}
	case 2:
		if !seen["allowedNetwork"] {
			return cfg, domain.ErrInvalid
		}
		if _, e = identitytls.NewLANScope(host, cfg.AllowedNetwork); e != nil {
			return cfg, e
		}
	default:
		return cfg, domain.ErrInvalid
	}
	return cfg, nil
}

func loadDeployment(path string) (*identityDeployment, error) {
	path, e := filepath.Abs(path)
	if e != nil {
		return nil, e
	}
	raw, e := boundedFile(path, 4096)
	if e != nil {
		return nil, fmt.Errorf("deployment config: %w", e)
	}
	cfg, e := parseDeploymentConfig(raw)
	if e != nil {
		return nil, fmt.Errorf("invalid deployment config")
	}
	dir := filepath.Dir(path)
	serviceRoot, e := boundedFile(filepath.Join(dir, "server-root.der"), 8192)
	if e != nil {
		return nil, fmt.Errorf("server root: %w", e)
	}
	clientRoot, e := boundedFile(filepath.Join(dir, "client-root.der"), 8192)
	if e != nil {
		return nil, fmt.Errorf("client root: %w", e)
	}
	if domain.CertificateDigest(serviceRoot) != cfg.ServiceRootDigest || domain.CertificateDigest(clientRoot) != cfg.ClientRootDigest {
		return nil, fmt.Errorf("configured root fingerprint mismatch")
	}
	cert, e := boundedFile(filepath.Join(dir, "server-cert.pem"), 32768)
	if e != nil {
		return nil, fmt.Errorf("server certificate: %w", e)
	}
	key, e := boundedFile(filepath.Join(dir, "server-key.pem"), 32768)
	if e != nil {
		return nil, fmt.Errorf("server key: %w", e)
	}
	defer clear(key)
	server, e := tls.X509KeyPair(cert, key)
	if e != nil {
		return nil, fmt.Errorf("invalid server certificate/key pair")
	}
	roots, e := identitytls.ValidateDeploymentCertificates(cfg.ServiceName, serviceRoot, clientRoot, server, time.Now())
	if e != nil {
		return nil, e
	}
	leaf, _ := x509.ParseCertificate(server.Certificate[0])
	root, _ := x509.ParseCertificate(serviceRoot)
	until := leaf.NotAfter
	if root.NotAfter.Before(until) {
		until = root.NotAfter
	}
	return &identityDeployment{cfg: cfg, dir: dir, server: server, roots: roots, serviceUntil: until}, nil
}

// Exclusive-create lock for cooperative local operators. A crash requires
// explicit recovery; never silently steal the lock or start a second writer.
func (d *identityDeployment) lock() (func() error, error) {
	path := filepath.Join(d.dir, ".deployment.lock")
	f, e := os.OpenFile(path, os.O_CREATE|os.O_EXCL|os.O_WRONLY, 0600)
	if e != nil {
		return nil, fmt.Errorf("deployment locked or unavailable; stop the other instance or inspect recovery: %w", e)
	}
	if e = f.Close(); e != nil {
		return nil, e
	}
	return func() error { return os.Remove(path) }, nil
}
func (d *identityDeployment) statePath(parts ...string) string {
	return filepath.Join(append([]string{d.dir, "state"}, parts...)...)
}
func (d *identityDeployment) stateBinding() []byte {
	return []byte("orbireach-deployment-v1\n" + d.cfg.ServiceName + "\n" + d.cfg.ServiceRootDigest + "\n" + d.cfg.ClientRootDigest + "\n")
}
func (d *identityDeployment) initialize() error {
	if e := os.Mkdir(d.statePath(), 0700); e != nil {
		return e
	}
	if _, e := persistence.InitializeCertificateLedger(d.statePath("ledger")); e != nil {
		return e
	}
	if e := persistence.NewIdentityFile(d.statePath("identity.json")).Save(domain.EmptyIdentitySnapshot()); e != nil {
		return e
	}
	f, e := os.OpenFile(d.statePath("binding"), os.O_CREATE|os.O_EXCL|os.O_WRONLY, 0600)
	if e != nil {
		return e
	}
	if _, e = f.Write(d.stateBinding()); e != nil {
		f.Close()
		return e
	}
	if e = f.Sync(); e != nil {
		f.Close()
		return e
	}
	return f.Close()
}
func (d *identityDeployment) openState() (*persistence.CertificateLedgerFile, *application.IdentityRegistry, error) {
	info, e := os.Lstat(d.statePath())
	if e != nil || !info.IsDir() || info.Mode()&os.ModeSymlink != 0 {
		return nil, nil, fmt.Errorf("deployment state missing or invalid; explicit init or recovery required")
	}
	raw, e := boundedFile(d.statePath("binding"), 4096)
	if e != nil || !bytes.Equal(raw, d.stateBinding()) {
		return nil, nil, fmt.Errorf("deployment state binding mismatch; recovery required")
	}
	// Never recreate missing identity storage. OpenIdentityRegistry may otherwise
	// initialize an empty legacy development catalog.
	if _, e = boundedFile(d.statePath("identity.json"), 1024*1024); e != nil {
		return nil, nil, e
	}
	ledger, e := persistence.OpenCertificateLedger(d.statePath("ledger"))
	if e != nil {
		return nil, nil, e
	}
	store := persistence.NewIdentityFile(d.statePath("identity.json"))
	snapshot, e := store.Load()
	if e != nil || snapshot.Version != domain.IdentityCatalogVersion {
		return nil, nil, fmt.Errorf("current identity catalog required; manual migration or recovery required")
	}
	registry, e := application.OpenIdentityRegistry(store, time.Now)
	return ledger, registry, e
}
func (d *identityDeployment) binder() (ports.StatusConnectionBinder, error) {
	ledger, registry, e := d.openState()
	if e != nil {
		return nil, e
	}
	return application.NewProvisionedDirectoryBinder(registry, ledger, time.Now)
}

// Admission is offline, only after the operator compares the exact certificate
// and public-key fingerprints through a trusted independent channel. A record
// is not authentication: possession and chain are still verified on connection.
func (d *identityDeployment) admit(der []byte, digest, identity string) error {
	rec, e := domain.DescribeClientCertificate(der)
	if e != nil || !rec.ValidAt(time.Now()) || rec.CertificateID != digest || rec.IdentityID != identity {
		return domain.ErrUnauthorized
	}
	leaf, e := x509.ParseCertificate(der)
	if e != nil {
		return domain.ErrInvalid
	}
	if _, e = leaf.Verify(x509.VerifyOptions{Roots: d.roots, CurrentTime: time.Now(), KeyUsages: []x509.ExtKeyUsage{x509.ExtKeyUsageClientAuth}}); e != nil {
		return domain.ErrUnauthorized
	}
	ledger, _, e := d.openState()
	if e != nil {
		return e
	}
	return ledger.RecordIssued(rec)
}
func (d *identityDeployment) revoke(digest string) error {
	ledger, _, e := d.openState()
	if e != nil {
		return e
	}
	return ledger.Revoke(digest)
}
func (d *identityDeployment) serve(ctx context.Context, l *net.TCPListener, b ports.StatusConnectionBinder) error {
	if l == nil || b == nil || ctx == nil {
		return domain.ErrInvalid
	}
	defer l.Close()
	var scope identitytls.LANScope
	if d.cfg.Version == 2 {
		host, _, e := net.SplitHostPort(d.cfg.Listen)
		if e != nil {
			return e
		}
		scope, e = identitytls.NewLANScope(host, d.cfg.AllowedNetwork)
		if e != nil || !scope.AllowsListener(l.Addr()) {
			return domain.ErrUnauthorized
		}
	} else if !l.Addr().(*net.TCPAddr).IP.IsLoopback() {
		return domain.ErrUnauthorized
	}
	if !time.Now().Before(d.serviceUntil) {
		return domain.ErrUnauthorized
	}
	child, cancel := context.WithDeadline(ctx, d.serviceUntil)
	var active sync.WaitGroup
	defer func() { cancel(); active.Wait() }()
	stop := context.AfterFunc(child, func() { l.Close() })
	defer stop()
	slots := make(chan struct{}, 16)
	for {
		c, e := l.AcceptTCP()
		if e != nil {
			if child.Err() != nil || errors.Is(e, net.ErrClosed) {
				return nil
			}
			return e
		}
		select {
		case slots <- struct{}{}:
			active.Add(1)
			go func() {
				defer active.Done()
				defer func() { <-slots }()
				if d.cfg.Version == 2 {
					_ = identitytls.ServeProvisionedLANStatus(child, c, d.server, d.roots, b, 5*time.Second, scope)
				} else {
					_ = identitytls.ServeProvisionedLoopbackStatus(child, c, d.server, d.roots, b, 5*time.Second)
				}
			}()
		default:
			c.Close()
		}
	}
}

func runIdentityDeployment(ctx context.Context, config, action, certPath, digest, identity string, out io.Writer) (err error) {
	if action != "check" && action != "init" && action != "admit" && action != "revoke" && action != "serve" && action != "profile" {
		return fmt.Errorf("identity action must be check, init, admit, revoke, profile or serve")
	}
	if action == "admit" || action == "profile" {
		if certPath == "" || !domain.ValidCertificateDigest(digest) || !domain.ValidCertificateDigest(identity) {
			return fmt.Errorf("admit/profile requires public DER certificate and both independently verified full digests")
		}
	} else if action == "revoke" {
		if certPath != "" || identity != "" || !domain.ValidCertificateDigest(digest) {
			return domain.ErrInvalid
		}
	} else if certPath != "" || digest != "" || identity != "" {
		return domain.ErrInvalid
	}
	d, e := loadDeployment(config)
	if e != nil {
		return e
	}
	unlock, e := d.lock()
	if e != nil {
		return e
	}
	defer func() {
		if e := unlock(); err == nil {
			err = e
		}
	}()
	switch action {
	case "init":
		err = d.initialize()
	case "admit":
		var der []byte
		der, err = boundedFile(certPath, 8192)
		if err == nil {
			err = d.admit(der, digest, identity)
		}
	case "revoke":
		err = d.revoke(digest)
	case "profile":
		der, e := boundedFile(certPath, 8192)
		if e != nil {
			return e
		}
		return d.exportMobileProfile(der, digest, identity, out)
	case "check":
		_, err = d.binder()
	case "serve":
		b, e := d.binder()
		if e != nil {
			return e
		}
		addr, e := net.ResolveTCPAddr("tcp", d.cfg.Listen)
		if e != nil {
			return e
		}
		l, e := net.ListenTCP("tcp", addr)
		if e != nil {
			return e
		}
		defer l.Close()
		fmt.Fprintf(out, "OrbiReach authenticated status and device directory | %s | %s | TLS 1.3\n", l.Addr(), d.cfg.ServiceName)
		if d.cfg.Version == 2 {
			fmt.Fprintf(out, "Foreground private LAN service | allowed sources: %s | Ctrl+C stops all connections. No public listener or preview fallback.\n", d.cfg.AllowedNetwork)
		} else {
			fmt.Fprintln(out, "Foreground loopback service; Ctrl+C stops all connections. No preview fallback.")
		}
		return d.serve(ctx, l, b)
	}
	if err == nil {
		fmt.Fprintf(out, "identity deployment %s complete | %s\n", action, d.cfg.ServiceName)
	}
	return err
}

// exportMobileProfile packages only public certificates and reference identity
// from the explicitly provisioned service. A currently admitted exact client
// certificate is required. No private key or bearer secret leaves this tool.
func (d *identityDeployment) exportMobileProfile(der []byte, digest, identity string, out io.Writer) error {
	if d.cfg.Version != 2 {
		return fmt.Errorf("mobile profile requires explicit private LAN configuration")
	}
	host, portText, e := net.SplitHostPort(d.cfg.Listen)
	if e != nil {
		return e
	}
	port, e := strconv.Atoi(portText)
	if e != nil || port < 1 || port > 65535 {
		return domain.ErrInvalid
	}
	rec, e := domain.DescribeClientCertificate(der)
	if e != nil || rec.CertificateID != digest || rec.IdentityID != identity || !rec.ValidAt(time.Now()) {
		return domain.ErrUnauthorized
	}
	ledger, _, e := d.openState()
	if e != nil {
		return e
	}
	actual, revoked, e := ledger.Lookup(digest)
	if e != nil || revoked || actual != rec {
		return domain.ErrUnauthorized
	}
	leaf, e := x509.ParseCertificate(der)
	if e != nil {
		return e
	}
	if _, e = leaf.Verify(x509.VerifyOptions{Roots: d.roots, CurrentTime: time.Now(), KeyUsages: []x509.ExtKeyUsage{x509.ExtKeyUsageClientAuth}}); e != nil {
		return domain.ErrUnauthorized
	}
	publicRoot, e := boundedFile(filepath.Join(d.dir, "server-root.der"), 8192)
	if e != nil {
		return e
	}
	if domain.CertificateDigest(publicRoot) != d.cfg.ServiceRootDigest {
		return domain.ErrUnauthorized
	}
	return json.NewEncoder(out).Encode(struct {
		Version           int    `json:"version"`
		Route             string `json:"route"`
		Port              int    `json:"port"`
		ServiceName       string `json:"serviceName"`
		RootDER           []byte `json:"rootDER"`
		Certificate       []byte `json:"certificate"`
		Fingerprint       string `json:"fingerprint"`
		RootDigest        string `json:"rootDigest"`
		CertificateDigest string `json:"certificateDigest"`
	}{1, host, port, d.cfg.ServiceName, publicRoot, der, identity, d.cfg.ServiceRootDigest, digest})
}
