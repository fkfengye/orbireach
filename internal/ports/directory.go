package ports

import (
	"strings"
	"time"
	"universalremote/internal/domain"
)

type DirectoryCommand struct {
	Op          string `json:"op"`
	PeerID      string `json:"peerId,omitempty"`
	Fingerprint string `json:"fingerprint,omitempty"`
	ProposalID  string `json:"proposalId,omitempty"`
	SessionID   string `json:"sessionId,omitempty"`
	SignalKind  string `json:"signalKind,omitempty"`
	SDP         string `json:"sdp,omitempty"`
}

func lowerHex(s string, n int) bool {
	if len(s) != n {
		return false
	}
	for _, c := range s {
		if !(c >= '0' && c <= '9' || c >= 'a' && c <= 'f') {
			return false
		}
	}
	return true
}
func (c DirectoryCommand) Valid() bool {
	fieldsEmpty := c.PeerID == "" && c.Fingerprint == "" && c.ProposalID == ""
	sessionEmpty := c.SessionID == "" && c.SignalKind == "" && c.SDP == ""
	switch c.Op {
	case "list", "view-ready", "view-pause":
		return fieldsEmpty && sessionEmpty
	case "begin", "view-request":
		return lowerHex(c.PeerID, 32) && domain.ValidCertificateDigest(c.Fingerprint) && c.ProposalID == "" && sessionEmpty
	case "approve", "reject":
		return c.PeerID == "" && domain.ValidCertificateDigest(c.Fingerprint) && lowerHex(c.ProposalID, 32) && sessionEmpty
	case "revoke":
		return c.PeerID == "" && domain.ValidCertificateDigest(c.Fingerprint) && c.ProposalID == "" && sessionEmpty
	case "view-accept", "view-reject", "view-end":
		return fieldsEmpty && lowerHex(c.SessionID, 32) && c.SignalKind == "" && c.SDP == ""
	case "view-signal":
		return fieldsEmpty && lowerHex(c.SessionID, 32) && (c.SignalKind == "offer" || c.SignalKind == "answer") && validSDP(c.SDP)
	default:
		return false
	}
}
func validSDP(s string) bool { return len(s) >= 3 && len(s) <= 60000 && strings.HasPrefix(s, "v=0") }
func validOperation(s string) bool {
	switch s {
	case "list", "begin", "approve", "reject", "revoke", "view-ready", "view-pause", "view-request", "view-accept", "view-reject", "view-end", "view-signal":
		return true
	}
	return false
}

type DirectoryPeer struct {
	DeviceID    string `json:"deviceId"`
	Code        string `json:"code"`
	Fingerprint string `json:"fingerprint"`
	Paired      bool   `json:"paired"`
	CanReceive  bool   `json:"canReceive"`
}
type DirectoryProposal struct {
	ID              string    `json:"id"`
	PeerFingerprint string    `json:"peerFingerprint"`
	LocalApproved   bool      `json:"localApproved"`
	PeerApproved    bool      `json:"peerApproved"`
	Expires         time.Time `json:"expires"`
}
type DirectorySignal struct {
	SessionID string `json:"sessionId"`
	Kind      string `json:"kind"`
	SDP       string `json:"sdp"`
}

type DirectorySnapshot struct {
	SelfDeviceID    string              `json:"selfDeviceId"`
	ReceiveEnabled  bool                `json:"receiveEnabled"`
	View            *domain.Session     `json:"view,omitempty"`
	Signal          *DirectorySignal    `json:"signal,omitempty"`
	SelfCode        string              `json:"selfCode"`
	SelfFingerprint string              `json:"selfFingerprint"`
	Peers           []DirectoryPeer     `json:"peers"`
	Proposals       []DirectoryProposal `json:"proposals"`
}
type DirectoryResponse struct {
	Operation string            `json:"operation"`
	Result    string            `json:"result"`
	Snapshot  DirectorySnapshot `json:"snapshot"`
}

func (r DirectoryResponse) Valid(identity string) bool {
	if !validOperation(r.Operation) || (r.Result != "ok" && r.Result != "rejected") || r.Snapshot.SelfFingerprint != identity || !domain.ValidCertificateDigest(identity) || !domain.ValidDeviceCode(r.Snapshot.SelfCode) || !lowerHex(r.Snapshot.SelfDeviceID, 32) || r.Snapshot.Peers == nil || r.Snapshot.Proposals == nil || len(r.Snapshot.Peers) > 23 || len(r.Snapshot.Proposals) > 23 {
		return false
	}
	ids, peers, proposals := map[string]bool{}, map[string]bool{}, map[string]bool{}
	codes := map[string]bool{r.Snapshot.SelfCode: true}
	for _, p := range r.Snapshot.Peers {
		if !lowerHex(p.DeviceID, 32) || !domain.ValidDeviceCode(p.Code) || codes[p.Code] || !domain.ValidCertificateDigest(p.Fingerprint) || p.Fingerprint == identity || p.DeviceID == r.Snapshot.SelfDeviceID || ids[p.DeviceID] || peers[p.Fingerprint] {
			return false
		}
		codes[p.Code] = true
		ids[p.DeviceID] = true
		peers[p.Fingerprint] = true
	}
	pending := map[string]bool{}
	for _, p := range r.Snapshot.Proposals {
		if !lowerHex(p.ID, 32) || proposals[p.ID] || !peers[p.PeerFingerprint] || pending[p.PeerFingerprint] || p.LocalApproved && p.PeerApproved || p.Expires.IsZero() {
			return false
		}
		proposals[p.ID] = true
		pending[p.PeerFingerprint] = true
	}
	v := r.Snapshot.View
	if v == nil {
		return r.Snapshot.Signal == nil
	}
	if !lowerHex(v.ID, 32) || v.Scope != domain.ViewScope || (v.State != domain.Requested && v.State != domain.Accepted) || v.Expires.IsZero() || v.Host == v.Viewer || !v.Participant(r.Snapshot.SelfDeviceID) {
		return false
	}
	validPeer := false
	for _, p := range r.Snapshot.Peers {
		if p.DeviceID == v.Peer(r.Snapshot.SelfDeviceID) && p.Paired {
			validPeer = true
		}
	}
	if !validPeer {
		return false
	}
	if signal := r.Snapshot.Signal; signal != nil {
		if v.State != domain.Accepted || signal.SessionID != v.ID || !validSDP(signal.SDP) {
			return false
		}
		if signal.Kind == "offer" {
			return v.Host == r.Snapshot.SelfDeviceID
		}
		if signal.Kind == "answer" {
			return v.Viewer == r.Snapshot.SelfDeviceID
		}
		return false
	}
	return true
}

// DirectoryConnection exposes only own authenticated online directory and
// participant-bound pairing and view-only session signaling. No control commands or tokens.
type DirectoryConnection interface {
	StatusConnection
	Execute(DirectoryCommand) (DirectoryResponse, error)
}
