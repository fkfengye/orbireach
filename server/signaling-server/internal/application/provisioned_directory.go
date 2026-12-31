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
	commandErr := c.executeDirectoryCommand(cmd)
	snapshot, err := c.directorySnapshot()
	if err != nil {
		return ports.DirectoryResponse{}, err
	}
	result := "ok"
	if commandErr != nil {
		result = "rejected"
	}
	return ports.DirectoryResponse{Operation: cmd.Op, Result: result, Snapshot: snapshot}, nil
}

// 调用方已验证命令结构；各领域方法仍负责本次身份与权限。
func (c *certificateConnection) executeDirectoryCommand(cmd ports.DirectoryCommand) error {
	switch cmd.Op {
	case "list":
		return nil
	case "begin":
		_, err := c.service.beginPairingAsExpected(c.actor(), cmd.PeerID, cmd.Fingerprint)
		return err
	case "approve", "reject":
		return c.service.decidePairingAsExpected(c.actor(), cmd.ProposalID, cmd.Op == "approve", cmd.Fingerprint)
	case "revoke":
		return c.RevokeTrust(cmd.Fingerprint)
	case "view-ready", "view-pause":
		return c.setViewAvailability(cmd.Op == "view-ready")
	case "view-request":
		_, err := c.service.requestAsExpected(c.actor(), cmd.PeerID, cmd.Fingerprint)
		return err
	case "view-accept", "view-reject":
		_, err := c.Decide(cmd.SessionID, cmd.Op == "view-accept")
		return err
	case "view-end":
		return c.End(cmd.SessionID)
	case "view-signal":
		return c.Signal(cmd.SessionID, cmd.SignalKind, cmd.SDP)
	default:
		return ErrInvalid
	}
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
	snap := ports.DirectorySnapshot{
		SelfDeviceID: actor.device.ID, ReceiveEnabled: actor.device.CanShare,
		SelfCode: actor.device.Code, SelfFingerprint: actor.identityID,
		Peers: s.directoryPeersLocked(actor), Proposals: s.directoryProposalsLocked(actor),
	}
	snap.View, snap.Signal = s.directoryViewLocked(actor)
	// 消费事件与构建快照必须在同一锁内，避免移出授权范围后仍发出旧事件。
	actor.events = nil
	sort.Slice(snap.Peers, func(i, j int) bool { return snap.Peers[i].Fingerprint < snap.Peers[j].Fingerprint })
	sort.Slice(snap.Proposals, func(i, j int) bool { return snap.Proposals[i].ID < snap.Proposals[j].ID })
	return snap, nil
}

// 以下快照组装方法仅由已授权且持有 service.mu 的调用方调用。
func (s *Service) directoryPeersLocked(actor *record) []ports.DirectoryPeer {
	peers := []ports.DirectoryPeer{}
	for _, d := range s.devices {
		if d == actor || !s.bound(d) {
			continue
		}
		peers = append(peers, ports.DirectoryPeer{
			DeviceID: d.device.ID, Code: d.device.Code, Fingerprint: d.identityID,
			CanReceive: d.device.CanShare, Paired: s.trust.registry.Trusted(actor.identityID, d.identityID),
		})
	}
	return peers
}

func (s *Service) directoryProposalsLocked(actor *record) []ports.DirectoryProposal {
	proposals := []ports.DirectoryProposal{}
	for _, p := range s.trust.proposals {
		if !s.currentPairing(p) {
			continue
		}
		if p.A == actor.device.ID {
			proposals = append(proposals, ports.DirectoryProposal{
				ID: p.ID, PeerFingerprint: p.BIdentity, LocalApproved: p.AApproved,
				PeerApproved: p.BApproved, Expires: p.Expires.UTC(),
			})
		}
		if p.B == actor.device.ID {
			proposals = append(proposals, ports.DirectoryProposal{
				ID: p.ID, PeerFingerprint: p.AIdentity, LocalApproved: p.BApproved,
				PeerApproved: p.AApproved, Expires: p.Expires.UTC(),
			})
		}
	}
	return proposals
}

func (s *Service) directoryViewLocked(actor *record) (*domain.Session, *ports.DirectorySignal) {
	for _, session := range s.sessions {
		if !session.Participant(actor.device.ID) || session.State == domain.Closed || session.Scope != domain.ViewScope {
			continue
		}
		current := session
		if current.State != domain.Accepted {
			return &current, nil
		}
		for _, event := range actor.events {
			if event.Session.ID == current.ID && (event.Type == "offer" || event.Type == "answer") {
				return &current, &ports.DirectorySignal{SessionID: current.ID, Kind: event.Type, SDP: event.SDP}
			}
		}
		return &current, nil
	}
	return nil, nil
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
