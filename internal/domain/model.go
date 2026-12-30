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
	Code     string    `json:"code"`
	Name     string    `json:"name"`
	CanShare bool      `json:"canShare"`
	LastSeen time.Time `json:"lastSeen"`
}

// ValidDeviceCode validates a short, group-scoped locator. It is not a login
// credential and grants no permission to view or control a device.
func ValidDeviceCode(code string) bool {
	if len(code) != 9 || code[0] == '0' {
		return false
	}
	for _, c := range code {
		if c < '0' || c > '9' {
			return false
		}
	}
	return true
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
