package identitytls

import (
	"net"
	"testing"
)

func TestLANScopeBothEndpoints(t *testing.T) {
	s, e := NewLANScope("192.168.10.12", "192.168.10.0/24")
	if e != nil {
		t.Fatal(e)
	}
	a := func(ip string) *net.TCPAddr { return &net.TCPAddr{IP: net.ParseIP(ip)} }
	if !s.Allows(a("192.168.10.12"), a("192.168.10.45")) {
		t.Fatal("matching private endpoints denied")
	}
	for _, pair := range [][2]string{{"0.0.0.0", "192.168.10.45"}, {"192.168.10.13", "192.168.10.45"}, {"192.168.10.12", "192.168.11.45"}, {"192.168.10.12", "8.8.8.8"}, {"192.168.10.12", "127.0.0.1"}, {"192.168.10.12", "::1"}} {
		if s.Allows(a(pair[0]), a(pair[1])) {
			t.Fatal("unexpected route accepted", pair)
		}
	}
}
