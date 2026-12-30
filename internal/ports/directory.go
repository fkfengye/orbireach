package ports

import (
	"time"
	"universalremote/internal/domain"
)

type DirectoryCommand struct {
	Op          string `json:"op"`
	PeerID      string `json:"peerId,omitempty"`
	Fingerprint string `json:"fingerprint,omitempty"`
	ProposalID  string `json:"proposalId,omitempty"`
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
	switch c.Op {
	case "list":
		return c.PeerID == "" && c.Fingerprint == "" && c.ProposalID == ""
	case "begin":
		return lowerHex(c.PeerID, 32) && domain.ValidCertificateDigest(c.Fingerprint) && c.ProposalID == ""
	case "approve", "reject":
		return c.PeerID == "" && domain.ValidCertificateDigest(c.Fingerprint) && lowerHex(c.ProposalID, 32)
	case "revoke":
		return c.PeerID == "" && domain.ValidCertificateDigest(c.Fingerprint) && c.ProposalID == ""
	default:
		return false
	}
}

type DirectoryPeer struct {
	DeviceID    string `json:"deviceId"`
	Code        string `json:"code"`
	Fingerprint string `json:"fingerprint"`
	Paired      bool   `json:"paired"`
}
type DirectoryProposal struct {
	ID              string    `json:"id"`
	PeerFingerprint string    `json:"peerFingerprint"`
	LocalApproved   bool      `json:"localApproved"`
	PeerApproved    bool      `json:"peerApproved"`
	Expires         time.Time `json:"expires"`
}
type DirectorySnapshot struct {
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
	if (r.Operation != "list" && r.Operation != "begin" && r.Operation != "approve" && r.Operation != "reject" && r.Operation != "revoke") || (r.Result != "ok" && r.Result != "rejected") || r.Snapshot.SelfFingerprint != identity || !domain.ValidCertificateDigest(identity) || !domain.ValidDeviceCode(r.Snapshot.SelfCode) || r.Snapshot.Peers == nil || r.Snapshot.Proposals == nil || len(r.Snapshot.Peers) > 23 || len(r.Snapshot.Proposals) > 23 {
		return false
	}
	ids, peers, proposals := map[string]bool{}, map[string]bool{}, map[string]bool{}
	codes := map[string]bool{r.Snapshot.SelfCode: true}
	for _, p := range r.Snapshot.Peers {
		if !lowerHex(p.DeviceID, 32) || !domain.ValidDeviceCode(p.Code) || codes[p.Code] || !domain.ValidCertificateDigest(p.Fingerprint) || p.Fingerprint == identity || ids[p.DeviceID] || peers[p.Fingerprint] {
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
	return true
}

// DirectoryConnection exposes only own authenticated online directory and
// participant-bound pairing decisions. No media, control, tokens or events.
type DirectoryConnection interface {
	StatusConnection
	Execute(DirectoryCommand) (DirectoryResponse, error)
}
