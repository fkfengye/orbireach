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
}

func NewLANScope(local, network string) (LANScope, error) {
	addr, e := netip.ParseAddr(local)
	prefix, pe := netip.ParsePrefix(network)
	if e != nil || pe != nil || !addr.Is4() || !addr.IsPrivate() || !prefix.Addr().Is4() || !prefix.Addr().IsPrivate() || prefix.Bits() < 16 || prefix != prefix.Masked() || !prefix.Contains(addr) {
		return LANScope{}, domain.ErrInvalid
	}
	return LANScope{addr, prefix}, nil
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
	return ok && s.local.IsValid() && s.network.IsValid() && ip == s.local
}
func (s LANScope) Allows(local, remote net.Addr) bool {
	peer, ok := tcpIP(remote)
	return s.AllowsListener(local) && ok && peer.IsPrivate() && s.network.Contains(peer)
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
