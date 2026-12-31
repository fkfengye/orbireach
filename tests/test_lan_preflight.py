import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
from lan_preflight import evaluate


class LanPreflightTest(unittest.TestCase):
    def test_explicit_private_same_subnet_is_candidate_only(self):
        self.assertEqual(
            evaluate("192.168.50.12", 24, "192.168.50.13", "Private", True),
            "MANUAL_REVIEW_READY",
        )

    def test_public_or_unknown_network_requires_review(self):
        for category in ("Public", "DomainAuthenticated", "Unknown"):
            with self.subTest(category=category):
                self.assertEqual(
                    evaluate("192.168.50.12", 24, "192.168.50.13", category, True),
                    "NETWORK_CATEGORY_REVIEW",
                )
        self.assertEqual(
            evaluate("192.168.50.12", 24, "192.168.50.13", "Private", False),
            "NETWORK_APPROVAL_REQUIRED",
        )

    def test_invalid_local_endpoint_or_prefix(self):
        for ip, prefix in (("0.0.0.0", 24), ("127.0.0.1", 24), ("192.0.2.1", 24),
                           ("example.test", 24), ("192.168.50.12", 8),
                           ("192.168.50.0", 24), ("192.168.50.255", 24)):
            with self.subTest(ip=ip, prefix=prefix):
                self.assertEqual(
                    evaluate(ip, prefix, "192.168.50.13", "Private", True),
                    "LOCAL_ENDPOINT_INVALID",
                )

    def test_missing_stale_or_invalid_peer(self):
        for peer, expected in (("", "PEER_ADDRESS_REQUIRED"),
                               ("192.168.51.13", "PEER_DIFFERENT_SUBNET"),
                               ("192.168.50.12", "PEER_ENDPOINT_INVALID"),
                               ("192.168.50.255", "PEER_ENDPOINT_INVALID"),
                               ("192.168.50.0", "PEER_ENDPOINT_INVALID"),
                               ("8.8.8.8", "PEER_ENDPOINT_INVALID"),
                               ("::1", "PEER_ENDPOINT_INVALID")):
            with self.subTest(peer=peer):
                self.assertEqual(
                    evaluate("192.168.50.12", 24, peer, "Private", True),
                    expected,
                )


if __name__ == "__main__":
    unittest.main()
