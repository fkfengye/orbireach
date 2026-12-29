package application

import (
	"errors"
	"testing"
	"time"
	"universalremote/internal/domain"
)

const secret = "0123456789abcdef0123456789abcdef"

func testSvc(t *testing.T) (*Service, *time.Time, Credentials, Credentials, Credentials) {
	t.Helper()
	n := time.Unix(100, 0)
	s := New(secret, func() time.Time { return n })
	a, e := s.Register(secret, "viewer", false)
	if e != nil {
		t.Fatal(e)
	}
	b, e := s.Register(secret, "host", true)
	if e != nil {
		t.Fatal(e)
	}
	c, e := s.Register(secret, "other", true)
	if e != nil {
		t.Fatal(e)
	}
	return s, &n, a, b, c
}
func TestSessionLifecycle(t *testing.T) {
	s, _, a, b, c := testSvc(t)
	ss, e := s.Request(a.Token, b.Device.ID)
	if e != nil || ss.State != domain.Requested {
		t.Fatalf("%+v %v", ss, e)
	}
	if e = s.Signal(a.Token, ss.ID, "offer", "v=0\r\n"); !errors.Is(e, ErrConflict) {
		t.Fatal("signal before consent accepted", e)
	}
	if _, e = s.Decide(c.Token, ss.ID, true); !errors.Is(e, ErrNotFound) {
		t.Fatal("unrelated device approved", e)
	}
	if _, e = s.Decide(a.Token, ss.ID, true); !errors.Is(e, ErrNotFound) {
		t.Fatal("viewer self-approved", e)
	}
	if _, e = s.Request(c.Token, b.Device.ID); !errors.Is(e, ErrConflict) {
		t.Fatal("concurrent request accepted", e)
	}
	p, e := s.Poll(b.Token)
	if e != nil || len(p.Events) != 1 || p.Events[0].Type != "requested" {
		t.Fatalf("%+v %v", p, e)
	}
	ss, e = s.Decide(b.Token, ss.ID, true)
	if e != nil || ss.State != domain.Accepted || ss.Scope != "view" {
		t.Fatal(ss, e)
	}
	if e = s.Signal(c.Token, ss.ID, "offer", "v=0\r\n"); !errors.Is(e, ErrNotFound) {
		t.Fatal(e)
	}
	if e = s.Signal(b.Token, ss.ID, "offer", "v=0\r\n"); !errors.Is(e, ErrInvalid) {
		t.Fatal(e)
	}
	if e = s.Signal(b.Token, ss.ID, "answer", "v=0\r\n"); !errors.Is(e, ErrConflict) {
		t.Fatal("answer before offer accepted", e)
	}
	if e = s.Signal(a.Token, ss.ID, "offer", "v=0\r\n"); e != nil {
		t.Fatal(e)
	}
	if e = s.Signal(a.Token, ss.ID, "offer", "v=0\r\n"); !errors.Is(e, ErrConflict) {
		t.Fatal("replayed offer accepted", e)
	}
	if e = s.Signal(b.Token, ss.ID, "answer", "v=0\r\n"); e != nil {
		t.Fatal(e)
	}
	p, e = s.Poll(b.Token)
	if e != nil || len(p.Events) != 1 || p.Events[0].Type != "offer" {
		t.Fatalf("%+v %v", p, e)
	}
	p, e = s.Poll(a.Token)
	if e != nil || len(p.Events) != 2 || p.Events[0].Type != "accepted" || p.Events[1].Type != "answer" {
		t.Fatalf("%+v %v", p, e)
	}
	if e = s.End(b.Token, ss.ID); e != nil {
		t.Fatal(e)
	}
	if e = s.Signal(a.Token, ss.ID, "offer", "v=0\r\n"); !errors.Is(e, ErrConflict) {
		t.Fatal("signal after ended", e)
	}
}
func TestInvalidRegistration(t *testing.T) {
	s, _, a, b, _ := testSvc(t)
	if _, e := s.Register("bad", "viewer", false); !errors.Is(e, ErrUnauthorized) {
		t.Fatal(e)
	}
	if _, e := s.Register(secret, " ", true); !errors.Is(e, ErrInvalid) {
		t.Fatal(e)
	}
	if _, e := s.Request(a.Token, a.Device.ID); !errors.Is(e, ErrInvalid) {
		t.Fatal(e)
	}
	if _, e := s.Request("fake", b.Device.ID); !errors.Is(e, ErrUnauthorized) {
		t.Fatal(e)
	}
}
func TestDeclineAndRevoke(t *testing.T) {
	s, _, a, b, _ := testSvc(t)
	ss, _ := s.Request(a.Token, b.Device.ID)
	denied, e := s.Decide(b.Token, ss.ID, false)
	if e != nil || denied.State != domain.Closed {
		t.Fatal(denied, e)
	}
	ss, e = s.Request(a.Token, b.Device.ID)
	if e != nil {
		t.Fatal(e)
	}
	_, e = s.Decide(b.Token, ss.ID, true)
	if e != nil {
		t.Fatal(e)
	}
	if e = s.Logout(b.Token); e != nil {
		t.Fatal(e)
	}
	p, e := s.Poll(a.Token)
	if e != nil {
		t.Fatal(e)
	}
	found := false
	for _, v := range p.Sessions {
		if v.ID == ss.ID && v.State == domain.Closed {
			found = true
		}
	}
	if !found {
		t.Fatal("revocation not reflected")
	}
	if _, e = s.Poll(b.Token); !errors.Is(e, ErrUnauthorized) {
		t.Fatal(e)
	}
}
func TestExpiry(t *testing.T) {
	s, n, a, b, _ := testSvc(t)
	ss, _ := s.Request(a.Token, b.Device.ID)
	for i := 0; i < 4; i++ {
		*n = n.Add(25 * time.Second)
		s.Poll(a.Token)
		s.Poll(b.Token)
	}
	if _, e := s.Decide(b.Token, ss.ID, true); !errors.Is(e, ErrConflict) {
		t.Fatal("expired request accepted", e)
	}
	*n = n.Add(36 * time.Second)
	if _, e := s.Poll(a.Token); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("offline token accepted", e)
	}
}
