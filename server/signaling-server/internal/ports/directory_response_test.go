package ports

import (
	"strings"
	"testing"
	"time"
	"universalremote/internal/domain"
)

func fixedDirectoryResponse() DirectoryResponse {
	self := strings.Repeat("1", 32)
	peer := strings.Repeat("2", 32)
	identity := strings.Repeat("a", 64)
	fingerprint := strings.Repeat("b", 64)
	return DirectoryResponse{
		Operation: "list", Result: "ok",
		Snapshot: DirectorySnapshot{
			SelfDeviceID: self, SelfCode: "123456789", SelfFingerprint: identity,
			Peers:     []DirectoryPeer{{DeviceID: peer, Code: "234567891", Fingerprint: fingerprint, Paired: true}},
			Proposals: []DirectoryProposal{},
		},
	}
}
func TestDirectoryResponseBoundaries(t *testing.T) {
	now := time.Date(2026, 12, 31, 0, 0, 0, 0, time.UTC)
	identity := strings.Repeat("a", 64)
	accepted := func(r *DirectoryResponse) {
		r.Snapshot.View = &domain.Session{ID: strings.Repeat("3", 32), Host: r.Snapshot.SelfDeviceID,
			Viewer: r.Snapshot.Peers[0].DeviceID, State: domain.Accepted, Scope: domain.ViewScope, Expires: now.Add(time.Minute)}
	}
	proposal := func(r *DirectoryResponse) {
		r.Snapshot.Proposals = append(r.Snapshot.Proposals, DirectoryProposal{ID: strings.Repeat("4", 32),
			PeerFingerprint: r.Snapshot.Peers[0].Fingerprint, LocalApproved: true, Expires: now.Add(time.Minute)})
	}
	for _, c := range []struct {
		name   string
		mutate func(*DirectoryResponse)
		valid  bool
	}{
		{"empty proposals and one peer", func(*DirectoryResponse) {}, true},
		{"wrong identity", func(r *DirectoryResponse) { r.Snapshot.SelfFingerprint = strings.Repeat("c", 64) }, false},
		{"bad operation", func(r *DirectoryResponse) { r.Operation = "control" }, false},
		{"null peers", func(r *DirectoryResponse) { r.Snapshot.Peers = nil }, false},
		{"duplicate code", func(r *DirectoryResponse) { r.Snapshot.Peers[0].Code = r.Snapshot.SelfCode }, false},
		{"duplicate peer", func(r *DirectoryResponse) { r.Snapshot.Peers = append(r.Snapshot.Peers, r.Snapshot.Peers[0]) }, false},
		{"valid pending proposal", proposal, true},
		{"both already approved", func(r *DirectoryResponse) { proposal(r); r.Snapshot.Proposals[0].PeerApproved = true }, false},
		{"unknown proposal identity", func(r *DirectoryResponse) {
			proposal(r)
			r.Snapshot.Proposals[0].PeerFingerprint = strings.Repeat("c", 64)
		}, false},
		{"duplicate proposal", func(r *DirectoryResponse) {
			proposal(r)
			r.Snapshot.Proposals = append(r.Snapshot.Proposals, r.Snapshot.Proposals[0])
		}, false},
		{"accepted view", accepted, true},
		{"unpaired counterpart", func(r *DirectoryResponse) { accepted(r); r.Snapshot.Peers[0].Paired = false }, false},
		{"nonparticipant view", func(r *DirectoryResponse) { accepted(r); r.Snapshot.View.Host = strings.Repeat("9", 32) }, false},
		{"nonview scope", func(r *DirectoryResponse) { accepted(r); r.Snapshot.View.Scope = "control" }, false},
		{"matching host offer", func(r *DirectoryResponse) {
			accepted(r)
			r.Snapshot.Signal = &DirectorySignal{SessionID: r.Snapshot.View.ID, Kind: "offer", SDP: "v=0"}
		}, true},
		{"wrong direction", func(r *DirectoryResponse) {
			accepted(r)
			r.Snapshot.Signal = &DirectorySignal{SessionID: r.Snapshot.View.ID, Kind: "answer", SDP: "v=0"}
		}, false},
		{"stale signal", func(r *DirectoryResponse) {
			accepted(r)
			r.Snapshot.Signal = &DirectorySignal{SessionID: strings.Repeat("5", 32), Kind: "offer", SDP: "v=0"}
		}, false},
		{"requested cannot signal", func(r *DirectoryResponse) {
			accepted(r)
			r.Snapshot.View.State = domain.Requested
			r.Snapshot.Signal = &DirectorySignal{SessionID: r.Snapshot.View.ID, Kind: "offer", SDP: "v=0"}
		}, false},
	} {
		t.Run(c.name, func(t *testing.T) {
			r := fixedDirectoryResponse()
			c.mutate(&r)
			if r.Valid(identity) != c.valid {
				t.Fatalf("unexpected validity: %v", c.valid)
			}
		})
	}
}
