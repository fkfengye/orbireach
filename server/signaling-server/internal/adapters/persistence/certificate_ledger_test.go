package persistence

import (
	"errors"
	"os"
	"path/filepath"
	"testing"
	"time"
	"universalremote/internal/domain"
)

func syntheticCertificateRecord() domain.CertificateRecord {
	now := time.Unix(1000, 0).UTC()
	return domain.CertificateRecord{CertificateID: domain.CertificateDigest([]byte("cert")), IdentityID: domain.CertificateDigest([]byte("key")), NotBefore: now, NotAfter: now.Add(time.Hour)}
}
func TestCertificateLedgerExclusiveAdmissionAndDurableRevocation(t *testing.T) {
	dir := filepath.Join(t.TempDir(), "ledger")
	if _, e := OpenCertificateLedger(dir); e == nil {
		t.Fatal("missing ledger silently initialized")
	}
	f, e := InitializeCertificateLedger(dir)
	if e != nil {
		t.Fatal(e)
	}
	if _, e = InitializeCertificateLedger(dir); e == nil {
		t.Fatal("existing ledger reinitialized")
	}
	r := syntheticCertificateRecord()
	if _, _, e = f.Lookup(r.CertificateID); !errors.Is(e, domain.ErrNotFound) {
		t.Fatal("unknown admitted", e)
	}
	if e = f.RecordIssued(r); e != nil {
		t.Fatal(e)
	}
	if e = f.RecordIssued(r); e == nil {
		t.Fatal("immutable record overwritten")
	}
	if e = f.Revoke(r.CertificateID); e != nil {
		t.Fatal(e)
	}
	g, e := OpenCertificateLedger(dir)
	if e != nil {
		t.Fatal(e)
	}
	actual, revoked, e := g.Lookup(r.CertificateID)
	if e != nil || !revoked || actual != r {
		t.Fatal("revocation not retained", e)
	}
	if e = g.RecordIssued(r); e == nil {
		t.Fatal("revoked record reauthorized")
	}
	if e = g.Revoke(r.CertificateID); e != nil {
		t.Fatal("idempotent revoke", e)
	}
}
func TestCertificateLedgerIncompleteMarkerAndCorruptionDeny(t *testing.T) {
	dir := filepath.Join(t.TempDir(), "ledger")
	f, e := InitializeCertificateLedger(dir)
	if e != nil {
		t.Fatal(e)
	}
	r := syntheticCertificateRecord()
	if e = f.RecordIssued(r); e != nil {
		t.Fatal(e)
	}
	if e = os.WriteFile(filepath.Join(dir, "revoked-"+r.CertificateID+".marker"), nil, 0600); e != nil {
		t.Fatal(e)
	}
	g, e := OpenCertificateLedger(dir)
	if e != nil {
		t.Fatal(e)
	}
	if _, revoked, e := g.Lookup(r.CertificateID); e == nil || !revoked {
		t.Fatal("partial tombstone did not deny", e)
	}
	if _, _, e = g.Lookup("../bad"); e == nil {
		t.Fatal("invalid path accepted")
	}
	other := r
	other.CertificateID = domain.CertificateDigest([]byte("other"))
	if e = f.RecordIssued(other); e != nil {
		t.Fatal(e)
	}
	if e = os.WriteFile(filepath.Join(dir, "issued-"+other.CertificateID+".json"), []byte("{}"), 0600); e != nil {
		t.Fatal(e)
	}
	if _, denied, e := g.Lookup(other.CertificateID); e == nil || !denied {
		t.Fatal("corrupt issuance did not deny", e)
	}
	if e = os.Remove(filepath.Join(dir, "version")); e != nil {
		t.Fatal(e)
	}
	if _, e = OpenCertificateLedger(dir); e == nil {
		t.Fatal("missing version recreated")
	}
	if _, _, e = g.Lookup(r.CertificateID); e == nil {
		t.Fatal("ledger missing but used")
	}
}

func TestCertificateLedgerPendingRevocationBlocksReopen(t *testing.T) {
	dir := filepath.Join(t.TempDir(), "ledger")
	f, e := InitializeCertificateLedger(dir)
	if e != nil {
		t.Fatal(e)
	}
	r := syntheticCertificateRecord()
	if e = f.RecordIssued(r); e != nil {
		t.Fatal(e)
	}
	// Crash after intent creation, before tombstone. Even a partial intent
	// is sufficient to block reopening, never restore the old approval.
	if e = os.WriteFile(filepath.Join(dir, pendingRevocation), nil, 0600); e != nil {
		t.Fatal(e)
	}
	if _, e = OpenCertificateLedger(dir); e == nil {
		t.Fatal("interrupted revoke reopened old state")
	}
	if _, denied, e := f.Lookup(r.CertificateID); e == nil || !denied {
		t.Fatal("interrupted revoke admitted old record")
	}
}
