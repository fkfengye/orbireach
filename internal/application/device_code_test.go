package application

import (
	"errors"
	"testing"
	"universalremote/internal/domain"
)

func TestFriendlyDeviceCodeIsLocatorNotAuthorization(t *testing.T) {
	s, _, a, b, c := testSvc(t)
	for _, x := range []Credentials{a, b, c} {
		if !domain.ValidDeviceCode(x.Device.Code) {
			t.Fatal("invalid device code", x.Device.Code)
		}
	}
	if a.Device.Code == b.Device.Code || a.Device.Code == c.Device.Code || b.Device.Code == c.Device.Code {
		t.Fatal("duplicate device code")
	}
	if _, e := s.Request("", b.Device.Code); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("code authorized unauthenticated request", e)
	}
	ss, e := s.Request(a.Token, b.Device.Code)
	if e != nil || ss.Host != b.Device.ID || ss.State != domain.Requested {
		t.Fatal("code did not locate exact host", ss, e)
	}
	if _, e = s.Decide(a.Token, ss.ID, true); !errors.Is(e, ErrNotFound) {
		t.Fatal("self approval", e)
	}
	if e = s.Signal(a.Token, ss.ID, "offer", "v=0"); !errors.Is(e, ErrConflict) {
		t.Fatal("pre-consent signaling accepted", e)
	}
	if _, e = s.Decide(b.Token, ss.ID, false); e != nil {
		t.Fatal(e)
	}
	if e = s.Logout(b.Token); e != nil {
		t.Fatal(e)
	}
	if _, e = s.Request(a.Token, b.Device.Code); !errors.Is(e, ErrInvalid) {
		t.Fatal("stale code accepted", e)
	}
	d, e := s.Register(secret, "new host", true)
	if e != nil || d.Device.Code == b.Device.Code {
		t.Fatal("retired code reused", e)
	}
	if _, e = s.Request(a.Token, "123 456 789"); !errors.Is(e, ErrInvalid) {
		t.Fatal("server accepted noncanonical code", e)
	}
}
