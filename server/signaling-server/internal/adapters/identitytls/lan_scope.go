package identitytls

import (
	"net"
	"net/netip"
	"universalremote/internal/domain"
)

// LANScope is an explicit operator-chosen numeric IPv4 interface and private
// source CIDR. It never discovers interfaces, installs firewall rules, opens
// listeners, proxies traffic or permits public/wildcard addresses.
type LANScope struct {
	local   netip.Addr
	network netip.Prefix
	peers   map[netip.Addr]struct{}
}

func NewLANScope(local, network string) (LANScope, error) {
	addr, e := netip.ParseAddr(local)
	prefix, pe := netip.ParsePrefix(network)
	if e != nil || pe != nil || !addr.Is4() || !addr.IsPrivate() ||
		!prefix.Addr().Is4() || !prefix.Addr().IsPrivate() || prefix.Bits() < 16 ||
		prefix != prefix.Masked() || !prefix.Contains(addr) {
		return LANScope{}, domain.ErrInvalid
	}
	return LANScope{local: addr, network: prefix}, nil
}

// NewExactLANScope 仅接收明确批准的私有 IPv4 对端，包括本机地址。
// 不接受网段、通配地址、重复地址或未经批准的同网段设备。
func NewExactLANScope(local string, approvedPeers []string) (LANScope, error) {
	addr, valid := exactPrivateIPv4(local)
	if !valid || len(approvedPeers) == 0 || len(approvedPeers) > 24 {
		return LANScope{}, domain.ErrInvalid
	}
	peers := make(map[netip.Addr]struct{}, len(approvedPeers))
	for _, value := range approvedPeers {
		peer, valid := exactPrivateIPv4(value)
		if _, duplicate := peers[peer]; !valid || duplicate {
			return LANScope{}, domain.ErrInvalid
		}
		peers[peer] = struct{}{}
	}
	if _, containsLocal := peers[addr]; !containsLocal {
		return LANScope{}, domain.ErrInvalid
	}
	return LANScope{local: addr, peers: peers}, nil
}

func exactPrivateIPv4(value string) (netip.Addr, bool) {
	addr, err := netip.ParseAddr(value)
	return addr, err == nil && addr.Is4() && addr.IsPrivate() && addr.String() == value
}

func tcpIP(addr net.Addr) (netip.Addr, bool) {
	a, ok := addr.(*net.TCPAddr)
	if !ok || a == nil || a.Zone != "" {
		return netip.Addr{}, false
	}
	ip, ok := netip.AddrFromSlice(a.IP)
	return ip.Unmap(), ok
}
func (s LANScope) AllowsListener(addr net.Addr) bool {
	ip, ok := tcpIP(addr)
	return ok && s.local.IsValid() && (s.network.IsValid() || len(s.peers) > 0) && ip == s.local
}
func (s LANScope) Allows(local, remote net.Addr) bool {
	peer, ok := tcpIP(remote)
	if !s.AllowsListener(local) || !ok || !peer.IsPrivate() {
		return false
	}
	if len(s.peers) > 0 {
		_, approved := s.peers[peer]
		return approved
	}
	return s.network.Contains(peer)
}
func allowLoopback(raw net.Conn) bool {
	if raw == nil {
		return false
	}
	for _, a := range []net.Addr{raw.LocalAddr(), raw.RemoteAddr()} {
		ip, ok := tcpIP(a)
		if !ok || !ip.IsLoopback() {
			return false
		}
	}
	return true
}
