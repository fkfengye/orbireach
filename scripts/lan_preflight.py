#!/usr/bin/env python3
"""Read-only LAN acceptance preflight; does not open a connection or listener."""

import argparse
from ipaddress import IPv4Address, IPv4Network

PRIVATE_RANGES = tuple(IPv4Network(value) for value in (
    "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16",
))


def private_endpoint(value):
    try:
        address = IPv4Address(value)
    except (ValueError, TypeError):
        return None
    if str(address) != value or not any(address in block for block in PRIVATE_RANGES):
        return None
    return address


def evaluate(local_ip, prefix, peer_ip, category, approved):
    local = private_endpoint(local_ip)
    if local is None or type(prefix) is not int or not 16 <= prefix <= 30:
        return "LOCAL_ENDPOINT_INVALID"
    network = IPv4Network((local, prefix), strict=False)
    if local in (network.network_address, network.broadcast_address):
        return "LOCAL_ENDPOINT_INVALID"
    # Windows 标记为私有也不代表网络所有者已许可联调，需独立确认。
    if category != "Private":
        return "NETWORK_CATEGORY_REVIEW"
    if approved is not True:
        return "NETWORK_APPROVAL_REQUIRED"
    if not peer_ip:
        return "PEER_ADDRESS_REQUIRED"
    peer = private_endpoint(peer_ip)
    if peer is None or peer in (local, network.network_address, network.broadcast_address):
        return "PEER_ENDPOINT_INVALID"
    if peer not in network:
        return "PEER_DIFFERENT_SUBNET"
    return "MANUAL_REVIEW_READY"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--local-ip", required=True)
    parser.add_argument("--prefix", type=int, required=True)
    parser.add_argument("--peer-ip", default="")
    parser.add_argument("--network-category", required=True)
    parser.add_argument("--confirmed-private-network", action="store_true")
    args = parser.parse_args()
    result = evaluate(args.local_ip, args.prefix, args.peer_ip,
                      args.network_category, args.confirmed_private_network)
    print(result)
    return 0 if result == "MANUAL_REVIEW_READY" else 2


if __name__ == "__main__":
    raise SystemExit(main())
