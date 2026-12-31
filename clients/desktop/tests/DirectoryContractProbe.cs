using System;
using System.IO;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace RemoteLink
{
    internal static class DirectoryContractProbe
    {
        private const string LocalId = "11111111111111111111111111111111";
        private const string PeerId = "22222222222222222222222222222222";
        private const string ProposalId = "33333333333333333333333333333333";
        private const string SessionId = "44444444444444444444444444444444";
        private const string LocalFingerprint = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private const string PeerFingerprint = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        private const string Expires = "2030-01-01T00:00:00Z";
        private static int passed;

        public static int Main(string[] args)
        {
            if (args.Length != 1) throw new ArgumentException("Shared fixture path required");
            SharedDirectoryContractProbe.Verify(args[0]);
            VerifyCommands();
            VerifyEnvelope();
            VerifyPeers();
            VerifyProposals();
            VerifyViewing();
            VerifyWireContract();
            VerifyDiagnostics();
            Console.WriteLine("PASS " + passed + " directory contract checks");
            return 0;
        }

        private static DirectoryResponse ValidResponse()
        {
            return new DirectoryResponse
            {
                operation = "list",
                result = "ok",
                snapshot = new DirectorySnapshot
                {
                    selfDeviceId = LocalId,
                    selfFingerprint = LocalFingerprint,
                    selfCode = "123456789",
                    peers = new[] { new DirectoryPeer
                    {
                        deviceId = PeerId, fingerprint = PeerFingerprint,
                        code = "223456789", paired = true, canReceive = true
                    }},
                    proposals = new DirectoryProposal[0]
                }
            };
        }

        private static DirectoryResponse ViewingResponse(bool accepted)
        {
            var response = ValidResponse();
            response.snapshot.view = new Session
            {
                id = SessionId, host = LocalId, viewer = PeerId,
                scope = "view", state = accepted ? "accepted" : "requested", expires = Expires
            };
            return response;
        }

        private static DirectoryProposal Proposal()
        {
            return new DirectoryProposal { id = ProposalId, peerFingerprint = PeerFingerprint, expires = Expires };
        }

        private static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
            passed++;
        }

        private static void Reject(Action<DirectoryResponse> mutate, string name)
        {
            var response = ValidResponse();
            mutate(response);
            RejectResponse(response, name);
        }

        private static void RejectResponse(DirectoryResponse response, string name)
        {
            try
            {
                response.Validate(LocalFingerprint);
            }
            catch (InvalidDataException)
            {
                passed++;
                return;
            }
            throw new InvalidOperationException("Accepted invalid " + name);
        }

        private static void VerifyCommands()
        {
            Check(new DirectoryCommand("view-ready").Valid(), "view-ready");
            Check(new DirectoryCommand("view-pause").Valid(), "view-pause");
            Check(new DirectoryCommand("begin", PeerId, PeerFingerprint).Valid(), "begin");
            Check(new DirectoryCommand("view-request", PeerId, PeerFingerprint).Valid(), "request");
            Check(new DirectoryCommand("approve", fp: PeerFingerprint, proposal: ProposalId).Valid(), "approve");
            Check(new DirectoryCommand("reject", fp: PeerFingerprint, proposal: ProposalId).Valid(), "reject");
            Check(new DirectoryCommand("revoke", fp: PeerFingerprint).Valid(), "revoke");
            foreach (string operation in new[] { "view-accept", "view-reject", "view-end" })
                Check(new DirectoryCommand(operation, session: SessionId).Valid(), operation);
            Check(new DirectoryCommand("view-signal", session: SessionId, kind: "offer", sdp: "v=0").Valid(), "offer");
            Check(!new DirectoryCommand("list").Valid(), "list is polled by transport, not queued");
            Check(!new DirectoryCommand("unknown").Valid(), "unsupported operation");
            Check(!new DirectoryCommand("begin", null, PeerFingerprint).Valid(), "null peer");
            Check(!new DirectoryCommand("approve", PeerId, PeerFingerprint, ProposalId).Valid(), "extra peer");
            Check(!new DirectoryCommand("view-ready", session: SessionId).Valid(), "extra session");
            Check(!new DirectoryCommand("view-signal", session: SessionId, kind: "candidate", sdp: "v=0").Valid(), "unknown signal");
            Check(DirectoryCommand.SDPValid("v=0" + new string('x', 59997)), "exact SDP byte cap");
            Check(!DirectoryCommand.SDPValid("v=0" + new string('x', 59998)), "over cap");
            Check(!DirectoryCommand.SDPValid("v=0" + new string('中', 20000)), "UTF8 bytes, not characters");
            Check(!DirectoryCommand.SDPValid(null), "null SDP");
        }

        private static void VerifyEnvelope()
        {
            ValidResponse().Validate(LocalFingerprint);
            passed++;
            Reject(r => r.operation = "invalid", "operation");
            Reject(r => r.result = "invalid", "result");
            Reject(r => r.snapshot = null, "missing snapshot");
            Reject(r => r.snapshot.selfFingerprint = PeerFingerprint, "self fingerprint");
            Reject(r => r.snapshot.selfDeviceId = "", "self ID");
            Reject(r => r.snapshot.selfCode = "023456789", "self code");
            Reject(r => r.snapshot.peers = null, "missing peers");
            Reject(r => r.snapshot.proposals = new DirectoryProposal[24], "proposal limit");
        }

        private static void VerifyPeers()
        {
            Reject(r => r.snapshot.peers[0] = null, "null peer");
            Reject(r => r.snapshot.peers[0].deviceId = LocalId, "peer equals self");
            Reject(r => r.snapshot.peers[0].fingerprint = LocalFingerprint, "peer fingerprint equals self");
            Reject(r => r.snapshot.peers[0].code = r.snapshot.selfCode, "duplicate code");
            Reject(r => r.snapshot.peers = new[] { r.snapshot.peers[0], r.snapshot.peers[0] }, "duplicate peer");
        }

        private static void VerifyProposals()
        {
            var valid = ValidResponse();
            valid.snapshot.proposals = new[] { Proposal() };
            valid.Validate(LocalFingerprint);
            Check(valid.snapshot.proposals[0].Deadline.Year == 2030, "proposal deadline parsed");
            Reject(r => r.snapshot.proposals = new[] { new DirectoryProposal { id = ProposalId, peerFingerprint = LocalFingerprint, expires = Expires } }, "unknown proposal peer");
            Reject(r => { var p = Proposal(); p.localApproved = true; p.peerApproved = true; r.snapshot.proposals = new[] { p }; }, "already approved proposal");
            Reject(r => { var p = Proposal(); p.expires = "bad"; r.snapshot.proposals = new[] { p }; }, "invalid proposal deadline");
            Reject(r => r.snapshot.proposals = new[] { Proposal(), Proposal() }, "duplicate proposal");
        }

        private static void VerifyViewing()
        {
            var accepted = ViewingResponse(true);
            accepted.snapshot.signal = new DirectorySignal { sessionId = SessionId, kind = "offer", sdp = "v=0" };
            accepted.Validate(LocalFingerprint);
            passed++;
            var requested = ViewingResponse(false);
            requested.Validate(LocalFingerprint);
            passed++;
            requested.snapshot.signal = accepted.snapshot.signal;
            RejectResponse(requested, "signal before consent");
            accepted.snapshot.signal.kind = "answer";
            RejectResponse(accepted, "signal wrong recipient");
            accepted = ViewingResponse(true);
            accepted.snapshot.peers[0].paired = false;
            RejectResponse(accepted, "unpaired viewing peer");
            accepted = ViewingResponse(true);
            accepted.snapshot.view.scope = "control";
            RejectResponse(accepted, "unapproved control scope");
            Reject(r => r.snapshot.signal = new DirectorySignal { sessionId = SessionId, kind = "offer", sdp = "v=0" }, "signal without view");
        }

        private static void VerifyDiagnostics()
        {
            var records = new List<string>();
            var diagnostics = new ClientDiagnostics("directory-test", records.Add);
            diagnostics.Report("session", "start");
            diagnostics.Report("session", "failed", new IOException("PRIVATE_PAYLOAD"));
            var parser = new JavaScriptSerializer();
            var first = parser.Deserialize<Dictionary<string, object>>(records[0]);
            var second = parser.Deserialize<Dictionary<string, object>>(records[1]);
            Check((string)first["traceId"] == (string)second["traceId"], "consistent trace ID");
            Check((string)second["errorType"] == "IOException", "exception type is recorded");
            Check(!records[1].Contains("PRIVATE_PAYLOAD"), "raw exception message redacted");
            Check(Convert.ToInt64(second["elapsedMs"]) >= 0, "elapsed time recorded");
            var unavailable = new ClientDiagnostics("test", record => { throw new IOException("sink"); });
            unavailable.Report("cleanup", "failed");
            Check(unavailable.LastSinkFailure == "IOException", "diagnostic failure is observable");
        }

        private static void VerifyWireContract()
        {
            var serializer = new JavaScriptSerializer();
            string command = serializer.Serialize(new DirectoryCommand("begin", PeerId, PeerFingerprint));
            var fields = serializer.Deserialize<Dictionary<string, object>>(command);
            Check(fields.ContainsKey("op") && (string)fields["op"] == "begin"
                && fields.ContainsKey("peerId"), "wire property names");
            var restored = serializer.Deserialize<DirectoryResponse>(serializer.Serialize(ValidResponse()));
            restored.Validate(LocalFingerprint);
            passed++;
        }
    }
}
