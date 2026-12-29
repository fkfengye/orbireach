package domain

import "time"

type State string

const (
	Requested State = "requested"
	Accepted  State = "accepted"
	Closed    State = "closed"
)

type Device struct {
	ID       string    `json:"id"`
	Name     string    `json:"name"`
	CanShare bool      `json:"canShare"`
	LastSeen time.Time `json:"lastSeen"`
}

type Session struct {
	ID      string    `json:"id"`
	Viewer  string    `json:"viewer"`
	Host    string    `json:"host"`
	State   State     `json:"state"`
	Expires time.Time `json:"expires"`
	Scope   string    `json:"scope"`
	Reason  string    `json:"reason,omitempty"`
}

func (s Session) Participant(id string) bool { return id == s.Host || id == s.Viewer }
func (s Session) Peer(id string) string {
	if id == s.Host {
		return s.Viewer
	}
	if id == s.Viewer {
		return s.Host
	}
	return ""
}
