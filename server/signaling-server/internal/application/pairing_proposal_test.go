package application

import (
	"errors"
	"testing"
	"time"
)

func TestExplicitPairProposalDoesNotReuseOrRefreshApproval(t *testing.T) {
	s, r, n, a, b, c := trustedTestService(t)
	p, err := s.beginPairing(a.Token, b.Device.ID)
	if err != nil {
		t.Fatal(err)
	}
	if p.ID == "" || p.AIdentity != s.devices[a.Device.ID].identityID || p.BIdentity != s.devices[b.Device.ID].identityID {
		t.Fatal("proposal missing verified participants")
	}
	if p.AApproved || p.BApproved {
		t.Fatal("request implicitly consented")
	}
	if _, err = s.beginPairing(b.Token, a.Device.ID); !errors.Is(err, ErrConflict) {
		t.Fatal("duplicate proposal renewed", err)
	}
	if err = s.decidePairing(c.Token, p.ID, true); !errors.Is(err, ErrNotFound) {
		t.Fatal("third party approval", err)
	}
	if err = s.decidePairing(a.Token, p.ID, true); err != nil {
		t.Fatal(err)
	}
	if err = s.decidePairing(a.Token, p.ID, true); !errors.Is(err, ErrConflict) {
		t.Fatal("same device double voted", err)
	}
	if r.Trusted(p.AIdentity, p.BIdentity) {
		t.Fatal("one vote created trust")
	}
	if err = s.decidePairing(b.Token, p.ID, false); err != nil {
		t.Fatal(err)
	}
	if err = s.decidePairing(b.Token, p.ID, true); !errors.Is(err, ErrNotFound) {
		t.Fatal("declined proposal reused", err)
	}
	next, err := s.beginPairing(a.Token, b.Device.ID)
	if err != nil || next.ID == p.ID {
		t.Fatal("fresh proposal not distinct", err)
	}
	if err = s.decidePairing(a.Token, p.ID, true); !errors.Is(err, ErrNotFound) {
		t.Fatal("old approval transferred", err)
	}
	if err = s.decidePairing(b.Token, next.ID, true); err != nil {
		t.Fatal(err)
	}
	if r.Trusted(next.AIdentity, next.BIdentity) {
		t.Fatal("stale approval paired peers")
	}
	for i := 0; i < 4; i++ {
		*n = n.Add(25 * time.Second)
		s.Poll(a.Token)
		s.Poll(b.Token)
	}
	if err = s.decidePairing(a.Token, next.ID, true); !errors.Is(err, ErrNotFound) {
		t.Fatal("expired proposal accepted", err)
	}
	final, err := s.beginPairing(a.Token, b.Device.ID)
	if err != nil {
		t.Fatal(err)
	}
	if err = s.decidePairing(a.Token, final.ID, true); err != nil {
		t.Fatal(err)
	}
	if err = s.decidePairing(b.Token, final.ID, true); err != nil {
		t.Fatal(err)
	}
	if !r.Trusted(final.AIdentity, final.BIdentity) {
		t.Fatal("fresh independent approval failed")
	}
	if err = s.decidePairing(a.Token, final.ID, true); !errors.Is(err, ErrNotFound) {
		t.Fatal("completed proposal replay", err)
	}
	if _, err = s.beginPairing(a.Token, b.Device.ID); !errors.Is(err, ErrConflict) {
		t.Fatal("already paired devices requested another proposal", err)
	}
}
func TestExplicitPairProposalDisappearsOnLogoutOrRevocation(t *testing.T) {
	s, _, _, a, b, _ := trustedTestService(t)
	p, err := s.beginPairing(a.Token, b.Device.ID)
	if err != nil {
		t.Fatal(err)
	}
	if err = s.decidePairing(a.Token, p.ID, true); err != nil {
		t.Fatal(err)
	}
	// Revoking a pending pair cancels it even if no persistent relationship exists.
	if err = s.revokeIdentityTrust(b.Token, p.AIdentity); err != nil {
		t.Fatal(err)
	}
	if err = s.decidePairing(b.Token, p.ID, true); !errors.Is(err, ErrNotFound) {
		t.Fatal("canceled proposal persisted", err)
	}
	p, err = s.beginPairing(a.Token, b.Device.ID)
	if err != nil {
		t.Fatal(err)
	}
	if err = s.Logout(a.Token); err != nil {
		t.Fatal(err)
	}
	if err = s.decidePairing(b.Token, p.ID, true); !errors.Is(err, ErrNotFound) {
		t.Fatal("logged out approval reused", err)
	}
}

func TestFailedPairApprovalCannotReplayProposal(t *testing.T) {
	s, r, _, a, b, _ := trustedTestService(t)
	p, err := s.beginPairing(a.Token, b.Device.ID)
	if err != nil {
		t.Fatal(err)
	}
	if err = s.decidePairing(a.Token, p.ID, true); err != nil {
		t.Fatal(err)
	}
	r.store.(*faultIdentityStore).fail = true
	if err = s.decidePairing(b.Token, p.ID, true); !errors.Is(err, ErrIdentityStoreUnavailable) {
		t.Fatal("failed approval persisted", err)
	}
	if r.Trusted(p.AIdentity, p.BIdentity) {
		t.Fatal("storage failure created trust")
	}
	if err = s.decidePairing(b.Token, p.ID, true); !errors.Is(err, ErrNotFound) {
		t.Fatal("failed proposal replayed", err)
	}
	if _, err = s.Request(a.Token, b.Device.ID); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("storage failure authorized viewing", err)
	}
}
