package application

import (
	"sort"
	"universalremote/internal/domain"
	"universalremote/internal/ports"
)

type directoryBinder struct{ svc *Service }
type directoryLease struct{ connection *certificateConnection }

func NewProvisionedDirectoryBinder(registry *IdentityRegistry, ledger ports.CertificateLedger, clock ports.Clock) (ports.StatusConnectionBinder, error) {
	b, e := newProvisionedCertificateService(registry, ledger, clock)
	if e != nil {
		return nil, e
	}
	return directoryBinder{b}, nil
}
func (b directoryBinder) BindStatusConnection(proof ports.VerifiedPeerProof) (ports.StatusConnection, error) {
	c, e := b.svc.openCertificateConnection(proof, "Authenticated device", false)
	if e != nil {
		return nil, e
	}
	return directoryLease{c}, nil
}
func (l directoryLease) Check() error { return l.connection.Check() }
func (l directoryLease) Close()       { l.connection.Close() }
func (l directoryLease) Execute(cmd ports.DirectoryCommand) (ports.DirectoryResponse, error) {
	if !cmd.Valid() {
		return ports.DirectoryResponse{}, ErrInvalid
	}
	c := l.connection
	var e error
	switch cmd.Op {
	case "list":
	case "begin":
		_, e = c.service.beginPairingAsExpected(c.actor(), cmd.PeerID, cmd.Fingerprint)
	case "approve", "reject":
		e = c.service.decidePairingAsExpected(c.actor(), cmd.ProposalID, cmd.Op == "approve", cmd.Fingerprint)
	case "revoke":
		e = c.RevokeTrust(cmd.Fingerprint)
	case "view-ready", "view-pause":
		e = c.setViewAvailability(cmd.Op == "view-ready")
	case "view-request":
		_, e = c.service.requestAsExpected(c.actor(), cmd.PeerID, cmd.Fingerprint)
	case "view-accept", "view-reject":
		_, e = c.Decide(cmd.SessionID, cmd.Op == "view-accept")
	case "view-end":
		e = c.End(cmd.SessionID)
	case "view-signal":
		e = c.Signal(cmd.SessionID, cmd.SignalKind, cmd.SDP)
	}
	snapshot, err := c.directorySnapshot()
	if err != nil {
		return ports.DirectoryResponse{}, err
	}
	result := "ok"
	if e != nil {
		result = "rejected"
	}
	return ports.DirectoryResponse{Operation: cmd.Op, Result: result, Snapshot: snapshot}, nil
}

func (c *certificateConnection) directorySnapshot() (ports.DirectorySnapshot, error) {
	s := c.service
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	actor, e := s.authorize(c.actor())
	if e != nil || !s.bound(actor) {
		return ports.DirectorySnapshot{}, ErrUnauthorized
	}
	snap := ports.DirectorySnapshot{SelfDeviceID: actor.device.ID, ReceiveEnabled: actor.device.CanShare, SelfCode: actor.device.Code, SelfFingerprint: actor.identityID, Peers: []ports.DirectoryPeer{}, Proposals: []ports.DirectoryProposal{}}
	for _, d := range s.devices {
		if d == actor || !s.bound(d) {
			continue
		}
		snap.Peers = append(snap.Peers, ports.DirectoryPeer{DeviceID: d.device.ID, Code: d.device.Code, Fingerprint: d.identityID, CanReceive: d.device.CanShare, Paired: s.trust.registry.Trusted(actor.identityID, d.identityID)})
	}
	for _, p := range s.trust.proposals {
		if !s.currentPairing(p) {
			continue
		}
		if p.A == actor.device.ID {
			snap.Proposals = append(snap.Proposals, ports.DirectoryProposal{ID: p.ID, PeerFingerprint: p.BIdentity, LocalApproved: p.AApproved, PeerApproved: p.BApproved, Expires: p.Expires.UTC()})
		}
		if p.B == actor.device.ID {
			snap.Proposals = append(snap.Proposals, ports.DirectoryProposal{ID: p.ID, PeerFingerprint: p.AIdentity, LocalApproved: p.BApproved, PeerApproved: p.AApproved, Expires: p.Expires.UTC()})
		}
	}
	// Only current participant-bound view state and at most one relevant
	// SDP event; no data from other sessions or history.
	for _, session := range s.sessions {
		if session.Participant(actor.device.ID) && session.State != domain.Closed && session.Scope == domain.ViewScope {
			ss := session
			snap.View = &ss
			break
		}
	}
	if snap.View != nil && snap.View.State == domain.Accepted {
		for _, event := range actor.events {
			if event.Session.ID == snap.View.ID && (event.Type == "offer" || event.Type == "answer") {
				snap.Signal = &ports.DirectorySignal{SessionID: snap.View.ID, Kind: event.Type, SDP: event.SDP}
				break
			}
		}
	}
	actor.events = nil
	sort.Slice(snap.Peers, func(i, j int) bool { return snap.Peers[i].Fingerprint < snap.Peers[j].Fingerprint })
	sort.Slice(snap.Proposals, func(i, j int) bool { return snap.Proposals[i].ID < snap.Proposals[j].ID })
	return snap, nil
}

// Availability advertises only willingness to receive requests. Pausing closes
// current hosted views, and a new session always needs separate approval.
func (c *certificateConnection) setViewAvailability(allow bool) error {
	s := c.service
	s.mu.Lock()
	defer s.mu.Unlock()
	s.expire()
	d, e := s.authorize(c.actor())
	if e != nil || !s.bound(d) {
		return ErrUnauthorized
	}
	d.device.CanShare = allow
	if !allow {
		for _, ss := range s.sessions {
			if ss.Host == d.device.ID && ss.State != domain.Closed {
				s.close(ss, "host paused incoming requests")
			}
		}
	}
	return nil
}
