//go:build windows

package persistence_test

import (
	"bytes"
	"errors"
	"os"
	"syscall"
	"testing"
	"universalremote/internal/adapters/persistence"
	"universalremote/internal/application"
)

func TestWindowsMigrationLockedPrimaryRetainsBackupAndFailsClosed(t *testing.T) {
	path, _, raw := legacyFileFixture(t)
	p, err := syscall.UTF16PtrFromString(path)
	if err != nil {
		t.Fatal(err)
	}
	// Permit reads but deny rename/delete on this disposable fixture.
	handle, err := syscall.CreateFile(p, syscall.GENERIC_READ, syscall.FILE_SHARE_READ|syscall.FILE_SHARE_WRITE, nil, syscall.OPEN_EXISTING, syscall.FILE_ATTRIBUTE_NORMAL, 0)
	if err != nil {
		t.Fatal(err)
	}
	store := persistence.NewIdentityFile(path)
	var r *application.IdentityRegistry
	func() { defer syscall.CloseHandle(handle); r, err = application.OpenIdentityRegistry(store, nil) }()
	if r != nil || !errors.Is(err, application.ErrIdentityStoreUnavailable) {
		t.Fatal("locked primary did not fail migration", err)
	}
	backup, e := os.ReadFile(path + ".v1-backup")
	if e != nil || !bytes.Equal(backup, raw) {
		t.Fatal("backup not retained", e)
	}
	primary, e := os.ReadFile(path)
	if e != nil || !bytes.Equal(primary, raw) {
		t.Fatal("locked primary changed", e)
	}
	if r, err = application.OpenIdentityRegistry(store, nil); r != nil || err == nil {
		t.Fatal("interrupted migration silently resumed", err)
	}
}
