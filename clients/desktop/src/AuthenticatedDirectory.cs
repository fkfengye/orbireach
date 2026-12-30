using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace RemoteLink
{
    // 属性名是现有 JSON 协议字段，不能在纯重构中改名。
    internal sealed class DirectoryCommand
    {
        private const int MaxSdpBytes = 60000;

        public string op { get; set; }
        public string peerId { get; set; }
        public string fingerprint { get; set; }
        public string proposalId { get; set; }
        public string sessionId { get; set; }
        public string signalKind { get; set; }
        public string sdp { get; set; }

        internal DirectoryCommand(string operation, string peer = "", string fp = "",
            string proposal = "", string session = "", string kind = "", string sdp = "")
        {
            op = operation;
            peerId = peer;
            fingerprint = fp;
            proposalId = proposal;
            sessionId = session;
            signalKind = kind;
            this.sdp = sdp;
        }

        private bool HasNoPeerFields
        {
            get { return peerId == "" && fingerprint == "" && proposalId == ""; }
        }

        private bool HasNoSessionFields
        {
            get { return sessionId == "" && signalKind == "" && sdp == ""; }
        }

        internal bool Valid()
        {
            // list 由传输层轮询发送，不允许作为用户操作进入排队通道。
            switch (op)
            {
                case "view-ready":
                case "view-pause":
                    return HasNoPeerFields && HasNoSessionFields;
                case "begin":
                case "view-request":
                    return ValidPeerRequest();
                case "approve":
                case "reject":
                    return ValidPairingDecision();
                case "revoke":
                    return peerId == "" && CertificateInspection.Hex(fingerprint, 64)
                        && proposalId == "" && HasNoSessionFields;
                case "view-accept":
                case "view-reject":
                case "view-end":
                    return HasNoPeerFields && CertificateInspection.Hex(sessionId, 32)
                        && signalKind == "" && sdp == "";
                case "view-signal":
                    return HasNoPeerFields && CertificateInspection.Hex(sessionId, 32)
                        && (signalKind == "offer" || signalKind == "answer") && SDPValid(sdp);
                default:
                    return false;
            }
        }

        private bool ValidPeerRequest()
        {
            return CertificateInspection.Hex(peerId, 32)
                && CertificateInspection.Hex(fingerprint, 64)
                && proposalId == "" && HasNoSessionFields;
        }

        private bool ValidPairingDecision()
        {
            return peerId == "" && CertificateInspection.Hex(fingerprint, 64)
                && CertificateInspection.Hex(proposalId, 32) && HasNoSessionFields;
        }

        internal static bool SDPValid(string value)
        {
            return value != null && value.Length >= 3
                && Encoding.UTF8.GetByteCount(value) <= MaxSdpBytes
                && value.StartsWith("v=0", StringComparison.Ordinal);
        }

        internal static bool IsKnownResponseOperation(string operation)
        {
            switch (operation)
            {
                case "list":
                case "begin":
                case "approve":
                case "reject":
                case "revoke":
                case "view-ready":
                case "view-pause":
                case "view-request":
                case "view-accept":
                case "view-reject":
                case "view-end":
                case "view-signal":
                    return true;
                default:
                    return false;
            }
        }
    }

    internal sealed class DirectoryPeer
    {
        public string deviceId { get; set; }
        public string code { get; set; }
        public string fingerprint { get; set; }
        public bool paired { get; set; }
        public bool canReceive { get; set; }
    }

    internal sealed class DirectoryProposal
    {
        public string id { get; set; }
        public string peerFingerprint { get; set; }
        public bool localApproved { get; set; }
        public bool peerApproved { get; set; }
        public string expires { get; set; }

        internal DateTimeOffset Deadline;
    }

    internal sealed class DirectorySignal
    {
        public string sessionId { get; set; }
        public string kind { get; set; }
        public string sdp { get; set; }
    }

    internal sealed class DirectorySnapshot
    {
        public string selfDeviceId { get; set; }
        public string selfFingerprint { get; set; }
        public string selfCode { get; set; }
        public bool receiveEnabled { get; set; }
        public Session view { get; set; }
        public DirectorySignal signal { get; set; }
        public DirectoryPeer[] peers { get; set; }
        public DirectoryProposal[] proposals { get; set; }
    }

    internal sealed class DirectoryResponse
    {
        private const int MaxPeerEntries = 23;

        public string operation { get; set; }
        public string result { get; set; }
        public DirectorySnapshot snapshot { get; set; }

        internal void Validate(string fingerprint)
        {
            ValidateEnvelope(fingerprint);
            var peerFingerprints = ValidatePeers(fingerprint);
            ValidateProposals(peerFingerprints);
            ValidateViewing();
        }

        private void ValidateEnvelope(string expectedFingerprint)
        {
            if (!DirectoryCommand.IsKnownResponseOperation(operation)
                || (result != "ok" && result != "rejected")
                || snapshot == null)
            {
                throw InvalidDirectory();
            }

            if (snapshot.selfFingerprint != expectedFingerprint
                || !FriendlyDeviceCode.Valid(snapshot.selfCode)
                || !CertificateInspection.Hex(snapshot.selfDeviceId, 32))
            {
                throw InvalidDirectory();
            }

            if (snapshot.peers == null || snapshot.proposals == null
                || snapshot.peers.Length > MaxPeerEntries || snapshot.proposals.Length > MaxPeerEntries)
            {
                throw InvalidDirectory();
            }
        }

        private static InvalidDataException InvalidDirectory()
        {
            return new InvalidDataException("Invalid authenticated directory");
        }

        private HashSet<string> ValidatePeers(string localFingerprint)
        {
            // 自身也加入设备码集合，避免对端使用与本机相同的展示码。
            var deviceCodes = new HashSet<string> { snapshot.selfCode };
            var peerFingerprints = new HashSet<string>();
            var deviceIds = new HashSet<string>();

            foreach (var peer in snapshot.peers)
            {
                if (peer == null || !CertificateInspection.Hex(peer.deviceId, 32)
                    || peer.deviceId == snapshot.selfDeviceId
                    || !FriendlyDeviceCode.Valid(peer.code) || !deviceCodes.Add(peer.code)
                    || !CertificateInspection.Hex(peer.fingerprint, 64) || peer.fingerprint == localFingerprint
                    || !peerFingerprints.Add(peer.fingerprint) || !deviceIds.Add(peer.deviceId))
                {
                    throw new InvalidDataException("Invalid peer");
                }
            }

            return peerFingerprints;
        }

        private void ValidateProposals(HashSet<string> peerFingerprints)
        {
            var proposalIds = new HashSet<string>();
            var pendingPeers = new HashSet<string>();

            foreach (var proposal in snapshot.proposals)
            {
                if (proposal == null || !CertificateInspection.Hex(proposal.id, 32)
                    || !proposalIds.Add(proposal.id) || !peerFingerprints.Contains(proposal.peerFingerprint)
                    || !pendingPeers.Add(proposal.peerFingerprint)
                    || (proposal.localApproved && proposal.peerApproved)
                    || !TryReadDeadline(proposal.expires, out proposal.Deadline))
                {
                    throw new InvalidDataException("Invalid pairing proposal");
                }
            }
        }

        private void ValidateViewing()
        {
            var viewing = snapshot.view;
            var signal = snapshot.signal;
            if (viewing == null)
            {
                if (signal != null) throw new InvalidDataException("Unexpected signal");
                return;
            }

            ValidateViewingSession(viewing);
            if (signal != null) ValidateViewingSignal(viewing, signal);
        }

        private void ValidateViewingSession(Session viewing)
        {
            string localDeviceId = snapshot.selfDeviceId;
            DateTimeOffset deadline;
            if (!CertificateInspection.Hex(viewing.id, 32)
                || viewing.scope != "view"
                || (viewing.state != "requested" && viewing.state != "accepted")
                || viewing.host == viewing.viewer
                || (viewing.host != localDeviceId && viewing.viewer != localDeviceId)
                || !TryReadDeadline(viewing.expires, out deadline))
            {
                throw new InvalidDataException("Invalid viewing session");
            }

            string remoteDeviceId = viewing.host == localDeviceId ? viewing.viewer : viewing.host;
            if (!snapshot.peers.Any(peer => peer.paired && peer.deviceId == remoteDeviceId))
            {
                throw new InvalidDataException("Invalid viewing session");
            }
        }

        private void ValidateViewingSignal(Session viewing, DirectorySignal signal)
        {
            bool correctRecipient = (signal.kind == "offer" && viewing.host == snapshot.selfDeviceId)
                || (signal.kind == "answer" && viewing.viewer == snapshot.selfDeviceId);

            // 信令只能属于当前已授权的同一会话，不得扩大为控制权限。
            if (viewing.state != "accepted" || signal.sessionId != viewing.id
                || !DirectoryCommand.SDPValid(signal.sdp) || !correctRecipient)
            {
                throw new InvalidDataException("Invalid viewing signal");
            }
        }

        private static bool TryReadDeadline(string value, out DateTimeOffset deadline)
        {
            return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out deadline);
        }
    }
}
