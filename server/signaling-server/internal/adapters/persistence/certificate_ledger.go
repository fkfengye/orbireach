package persistence

import (
	"bytes"
	"encoding/json"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"universalremote/internal/domain"
)

const certificateLedgerVersion = "orbireach-certificate-ledger-v1\n"
const revokedMarker = "revoked-v1\n"
const pendingRevocation = "pending-revocation"

// CertificateLedgerFile uses independent, exclusive-create public records and
// irreversible tombstones. Single writer development storage: no fallback,
// automatic recreation, key material, or guarantee against malicious local
// deletion/rollback, concurrent foreign writers or power loss.
type CertificateLedgerFile struct{ dir string }

func InitializeCertificateLedger(dir string) (*CertificateLedgerFile, error) {
	// Deliberately requires a new directory; never clears an existing ledger.
	if e := os.Mkdir(dir, 0700); e != nil {
		return nil, e
	}
	if e := createCertificateFile(filepath.Join(dir, "version"), []byte(certificateLedgerVersion)); e != nil {
		return nil, e
	}
	return OpenCertificateLedger(dir)
}
func OpenCertificateLedger(dir string) (*CertificateLedgerFile, error) {
	f := &CertificateLedgerFile{dir: dir}
	if e := f.check(); e != nil {
		return nil, e
	}
	return f, nil
}
func (f *CertificateLedgerFile) check() error {
	if f == nil || f.dir == "" {
		return domain.ErrInvalid
	}
	info, e := os.Lstat(f.dir)
	if e != nil {
		return e
	}
	if !info.IsDir() || info.Mode()&os.ModeSymlink != 0 {
		return domain.ErrInvalid
	}
	if _, e = os.Lstat(filepath.Join(f.dir, pendingRevocation)); e == nil {
		return fmt.Errorf("incomplete revocation; recovery required")
	} else if !os.IsNotExist(e) {
		return e
	}
	raw, e := readCertificateFile(filepath.Join(f.dir, "version"))
	if e != nil || string(raw) != certificateLedgerVersion {
		return fmt.Errorf("certificate ledger missing or invalid; recovery required")
	}
	return nil
}
func readCertificateFile(path string) ([]byte, error) {
	info, e := os.Lstat(path)
	if e != nil {
		return nil, e
	}
	if !info.Mode().IsRegular() || info.Size() > 4096 {
		return nil, domain.ErrInvalid
	}
	file, e := os.Open(path)
	if e != nil {
		return nil, e
	}
	defer file.Close()
	raw, e := io.ReadAll(io.LimitReader(file, 4097))
	if e != nil {
		return nil, e
	}
	if len(raw) > 4096 {
		return nil, domain.ErrLimit
	}
	return raw, nil
}
func createCertificateFile(path string, raw []byte) error {
	file, e := os.OpenFile(path, os.O_WRONLY|os.O_CREATE|os.O_EXCL, 0600)
	if e != nil {
		return e
	}
	// A failed, truncated or empty created file is never removed on failure.
	// In particular any revocation marker's presence denies authorization.
	return writeSynced(file, raw)
}
func (f *CertificateLedgerFile) paths(id string) (string, string, error) {
	if !domain.ValidCertificateDigest(id) {
		return "", "", domain.ErrInvalid
	}
	if e := f.check(); e != nil {
		return "", "", e
	}
	return filepath.Join(f.dir, "issued-"+id+".json"), filepath.Join(f.dir, "revoked-"+id+".marker"), nil
}
func (f *CertificateLedgerFile) RecordIssued(r domain.CertificateRecord) error {
	if e := r.Validate(); e != nil {
		return e
	}
	issued, revoked, e := f.paths(r.CertificateID)
	if e != nil {
		return e
	}
	if _, e = os.Lstat(revoked); e == nil {
		return domain.ErrConflict
	} else if !os.IsNotExist(e) {
		return e
	}
	raw, e := json.Marshal(r)
	if e != nil {
		return e
	}
	if e = createCertificateFile(issued, raw); e != nil {
		return e
	}
	actual, denied, e := f.Lookup(r.CertificateID)
	if e != nil || denied || actual != r {
		return fmt.Errorf("certificate issue readback failed")
	}
	return nil
}
func (f *CertificateLedgerFile) Lookup(id string) (domain.CertificateRecord, bool, error) {
	issued, revoked, e := f.paths(id)
	if e != nil {
		return domain.CertificateRecord{}, true, e
	}
	denied := false
	if _, e = os.Lstat(revoked); e == nil {
		denied = true
		raw, readErr := readCertificateFile(revoked)
		if readErr != nil || string(raw) != revokedMarker {
			return domain.CertificateRecord{}, true, fmt.Errorf("revocation marker requires recovery")
		}
	} else if !os.IsNotExist(e) {
		return domain.CertificateRecord{}, true, e
	}
	raw, e := readCertificateFile(issued)
	if os.IsNotExist(e) {
		return domain.CertificateRecord{}, true, domain.ErrNotFound
	}
	if e != nil {
		return domain.CertificateRecord{}, true, e
	}
	var rec domain.CertificateRecord
	if e = json.Unmarshal(raw, &rec); e != nil || rec.Validate() != nil || rec.CertificateID != id {
		return domain.CertificateRecord{}, true, domain.ErrInvalid
	}
	canonical, e := json.Marshal(rec)
	// Exact canonical encoding prevents ambiguous duplicate/alias JSON fields.
	if e != nil || !bytes.Equal(raw, canonical) {
		return domain.CertificateRecord{}, true, domain.ErrInvalid
	}
	return rec, denied, nil
}
func (f *CertificateLedgerFile) Revoke(id string) error {
	_, revoked, e := f.paths(id)
	if e != nil {
		return e
	}
	_, denied, e := f.Lookup(id)
	if e != nil {
		return e
	}
	if denied {
		return nil
	}
	// Write a durable intent before changing the record. If any following
	// operation fails, the remaining marker blocks reopening the ledger.
	intent := filepath.Join(f.dir, pendingRevocation)
	if e = createCertificateFile(intent, []byte(id+"\n")); e != nil {
		return e
	}
	if e = createCertificateFile(revoked, []byte(revokedMarker)); e != nil {
		return e
	}
	raw, e := readCertificateFile(revoked)
	if e != nil || string(raw) != revokedMarker {
		return fmt.Errorf("revocation readback failed")
	}
	if e = os.Remove(intent); e != nil {
		return e
	}
	return f.check()
}
