package application

import (
	"errors"
	"testing"
	"universalremote/internal/domain"
)

func TestClosedSessionDropsPendingSignaling(t *testing.T) {
	s, _, viewer, host, _ := testSvc(t)
	req, err := s.Request(viewer.Token, host.Device.ID)
	if err != nil {
		t.Fatal(err)
	}
	if _, err = s.Decide(host.Token, req.ID, true); err != nil {
		t.Fatal(err)
	}
	if err = s.Signal(viewer.Token, req.ID, "offer", "v=0\r\n"); err != nil {
		t.Fatal(err)
	}
	if err = s.End(viewer.Token, req.ID); err != nil {
		t.Fatal(err)
	}
	for _, token := range []string{viewer.Token, host.Token} {
		poll, err := s.Poll(token)
		if err != nil {
			t.Fatal(err)
		}
		if len(poll.Events) != 1 || poll.Events[0].Type != "closed" || poll.Events[0].Session.State != domain.Closed {
			t.Fatalf("stale authorized event survived close: %+v", poll.Events)
		}
	}
	if err = s.Signal(viewer.Token, req.ID, "offer", "v=0"); !errors.Is(err, ErrConflict) {
		t.Fatal(err)
	}
}
