// Package persistence implements storage adapters.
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

const maxCatalog = 1024 * 1024
const migrationBackupSuffix = ".v1-backup"

// IdentityFile is a bounded development catalog for public metadata, owned
// by a single registry writer. V1 migration preserves the exact original
// bytes in an exclusive backup/upgrade marker. The backup is never read as
// active state. A missing or rolled-back primary after migration fails closed.
// This is not a transactional production database or a defense against a
// malicious local process with access to the files.
type IdentityFile struct{ path string }

func NewIdentityFile(path string) *IdentityFile { return &IdentityFile{path: path} }

func readCatalogFile(path string) ([]byte, error) {
	info, err := os.Lstat(path)
	if err != nil {
		return nil, err
	}
	if !info.Mode().IsRegular() || info.Size() > maxCatalog {
		return nil, fmt.Errorf("invalid identity catalog file")
	}
	file, err := os.Open(path)
	if err != nil {
		return nil, err
	}
	defer file.Close()
	info, err = file.Stat()
	if err != nil {
		return nil, err
	}
	if !info.Mode().IsRegular() || info.Size() > maxCatalog {
		return nil, fmt.Errorf("invalid identity catalog file")
	}
	raw, err := io.ReadAll(io.LimitReader(file, maxCatalog+1))
	if err != nil {
		return nil, err
	}
	if len(raw) > maxCatalog {
		return nil, fmt.Errorf("identity catalog exceeds size limit")
	}
	return raw, nil
}

func (f *IdentityFile) readCurrent() (domain.IdentitySnapshot, []byte, error) {
	_, err := os.Lstat(f.path + migrationBackupSuffix)
	marked := err == nil
	if err != nil && !os.IsNotExist(err) {
		return domain.IdentitySnapshot{}, nil, err
	}
	raw, err := readCatalogFile(f.path)
	if os.IsNotExist(err) {
		if marked {
			return domain.IdentitySnapshot{}, nil, fmt.Errorf("migration backup exists but primary missing; recovery required")
		}
		return domain.EmptyIdentitySnapshot(), nil, nil
	}
	if err != nil {
		return domain.IdentitySnapshot{}, nil, err
	}
	s, err := decodeIdentityCatalog(raw)
	if err != nil {
		return domain.IdentitySnapshot{}, nil, err
	}
	if marked && s.Version == domain.LegacyIdentityCatalogVersion {
		return domain.IdentitySnapshot{}, nil, fmt.Errorf("legacy primary with migration marker; recovery required")
	}
	return s, raw, nil
}
func (f *IdentityFile) Load() (domain.IdentitySnapshot, error) {
	s, _, err := f.readCurrent()
	if err != nil {
		return domain.IdentitySnapshot{}, err
	}
	return s.Clone(), nil
}

func encodeCatalog(s domain.IdentitySnapshot) ([]byte, error) {
	raw, err := json.MarshalIndent(s.Clone(), "", "  ")
	if err != nil {
		return nil, err
	}
	raw = append(raw, '\n')
	if len(raw) > maxCatalog {
		return nil, fmt.Errorf("identity catalog exceeds size limit")
	}
	return raw, nil
}

func writeSynced(file *os.File, raw []byte) error {
	if _, err := file.Write(raw); err != nil {
		file.Close()
		return err
	}
	if err := file.Sync(); err != nil {
		file.Close()
		return err
	}
	return file.Close()
}

func (f *IdentityFile) Save(s domain.IdentitySnapshot) error {
	if s.Version != domain.IdentityCatalogVersion {
		return fmt.Errorf("only current identity catalog may be saved")
	}
	if err := s.Validate(); err != nil {
		return err
	}
	raw, err := encodeCatalog(s)
	if err != nil {
		return err
	}
	previous, original, err := f.readCurrent()
	if err != nil {
		return err
	}
	migrating := previous.Version == domain.LegacyIdentityCatalogVersion
	if migrating {
		expected, e := domain.MigrateIdentitySnapshot(previous)
		if e != nil {
			return e
		}
		canonical, e := encodeCatalog(expected)
		if e != nil {
			return e
		}
		if !bytes.Equal(raw, canonical) {
			return fmt.Errorf("migration must retain the complete legacy catalog")
		}
	}
	dir := filepath.Dir(f.path)
	if err = os.MkdirAll(dir, 0700); err != nil {
		return err
	}
	tmp, err := os.CreateTemp(dir, ".identity-*.tmp")
	if err != nil {
		return err
	}
	name := tmp.Name()
	defer os.Remove(name)
	if err = writeSynced(tmp, raw); err != nil {
		return err
	}
	if migrating {
		// If backup or replace fails, never remove the recovery marker silently.
		// A remaining V1 primary is not authorized on a later open.
		backup, e := os.OpenFile(f.path+migrationBackupSuffix, os.O_WRONLY|os.O_CREATE|os.O_EXCL, 0600)
		if e != nil {
			return e
		}
		if e = writeSynced(backup, original); e != nil {
			return e
		}
	}
	// Go does not guarantee atomic replacement on every non-Unix platform.
	// Re-read and validate the complete new primary before reporting success.
	if err = os.Rename(name, f.path); err != nil {
		return err
	}
	actual, _, err := f.readCurrent()
	if err != nil {
		return err
	}
	canonical, err := encodeCatalog(actual)
	if err != nil {
		return err
	}
	if !bytes.Equal(raw, canonical) {
		return fmt.Errorf("identity catalog write verification failed")
	}
	return nil
}
