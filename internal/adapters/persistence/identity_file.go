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

// IdentityFile is a bounded, versioned development catalog for public metadata.
// Each file is owned by one registry writer. This is not a credential vault or
// an account database; production persistence and platform key custody are
// separate milestones. A corrupt or unreadable existing file fails closed.
type IdentityFile struct{ path string }

func NewIdentityFile(path string) *IdentityFile { return &IdentityFile{path: path} }
func (f *IdentityFile) Load() (domain.IdentitySnapshot, error) {
	file, err := os.Open(f.path)
	if os.IsNotExist(err) {
		return domain.EmptyIdentitySnapshot(), nil
	}
	if err != nil {
		return domain.IdentitySnapshot{}, err
	}
	defer file.Close()
	info, err := file.Stat()
	if err != nil {
		return domain.IdentitySnapshot{}, err
	}
	if !info.Mode().IsRegular() || info.Size() > maxCatalog {
		return domain.IdentitySnapshot{}, fmt.Errorf("invalid identity catalog file")
	}
	raw, err := io.ReadAll(io.LimitReader(file, maxCatalog+1))
	if err != nil {
		return domain.IdentitySnapshot{}, err
	}
	if len(raw) > maxCatalog {
		return domain.IdentitySnapshot{}, fmt.Errorf("identity catalog exceeds size limit")
	}
	var s domain.IdentitySnapshot
	dec := json.NewDecoder(bytes.NewReader(raw))
	dec.DisallowUnknownFields()
	if err = dec.Decode(&s); err != nil {
		return domain.IdentitySnapshot{}, fmt.Errorf("invalid identity catalog: %w", err)
	}
	if err = dec.Decode(&struct{}{}); err != io.EOF {
		return domain.IdentitySnapshot{}, fmt.Errorf("trailing identity catalog data")
	}
	if err = s.Validate(); err != nil {
		return domain.IdentitySnapshot{}, err
	}
	return s.Clone(), nil
}
func (f *IdentityFile) Save(s domain.IdentitySnapshot) error {
	if err := s.Validate(); err != nil {
		return err
	}
	raw, err := json.MarshalIndent(s, "", "  ")
	if err != nil {
		return err
	}
	raw = append(raw, '\n')
	if len(raw) > maxCatalog {
		return fmt.Errorf("identity catalog exceeds size limit")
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
	if _, err = tmp.Write(raw); err != nil {
		tmp.Close()
		return err
	}
	if err = tmp.Sync(); err != nil {
		tmp.Close()
		return err
	}
	if err = tmp.Close(); err != nil {
		return err
	}
	// Replace from the same directory after the complete write. If replacement
	// fails, the previous file and in-memory state are retained.
	return os.Rename(name, f.path)
}
