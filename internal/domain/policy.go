// Package domain owns the view-only session rules, independent of HTTP or storage.
package domain

import (
	"errors"
	"strings"
	"time"
)

var (
	ErrUnauthorized = errors.New("unauthorized")
	ErrInvalid      = errors.New("invalid request")
	ErrConflict     = errors.New("device busy or session state conflict")
	ErrNotFound     = errors.New("not found")
	ErrLimit        = errors.New("limit reached")
)

const ViewScope = "view"

// ViewPolicy models an explicitly approved, expiring viewing session.
// It does not perform authentication or establish media on its own.
type ViewPolicy struct {
	RequestTTL, SessionTTL, ClosedTTL time.Duration
}

func (p ViewPolicy) Request(id string, viewer, host Device, now time.Time) (Session, error) {
	if id == "" || viewer.ID == "" || host.ID == "" || viewer.ID == host.ID || !host.CanShare {
		return Session{}, ErrInvalid
	}
	return Session{ID: id, Host: host.ID, Viewer: viewer.ID, State: Requested, Expires: now.Add(p.RequestTTL), Scope: ViewScope}, nil
}
func (p ViewPolicy) Decide(s Session, actor Device, accept bool, now time.Time) (Session, error) {
	if actor.ID == "" || actor.ID != s.Host {
		return Session{}, ErrNotFound
	}
	if s.State != Requested || s.Scope != ViewScope || !now.Before(s.Expires) {
		return Session{}, ErrConflict
	}
	if !accept {
		return p.Close(s, "declined", now), nil
	}
	if !actor.CanShare {
		return Session{}, ErrInvalid
	}
	s.State = Accepted
	s.Expires = now.Add(p.SessionTTL)
	return s, nil
}
func (p ViewPolicy) Signal(s Session, actor, kind, sdp, negotiation string, now time.Time) error {
	if actor == "" || !s.Participant(actor) {
		return ErrNotFound
	}
	if s.State != Accepted || s.Scope != ViewScope || !now.Before(s.Expires) {
		return ErrConflict
	}
	if len(sdp) < 3 || len(sdp) > 60000 || !strings.HasPrefix(sdp, "v=0") {
		return ErrInvalid
	}
	switch kind {
	case "offer":
		if actor != s.Viewer {
			return ErrInvalid
		}
		if negotiation != "" {
			return ErrConflict
		}
	case "answer":
		if actor != s.Host {
			return ErrInvalid
		}
		if negotiation != "offer" {
			return ErrConflict
		}
	default:
		return ErrInvalid
	}
	return nil
}
func (p ViewPolicy) Close(s Session, reason string, now time.Time) Session {
	s.State = Closed
	s.Reason = reason
	s.Expires = now.Add(p.ClosedTTL)
	return s
}
