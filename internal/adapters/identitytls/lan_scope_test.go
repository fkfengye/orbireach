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

func TestExactLANScopeOnlyApprovedEndpoints(t *testing.T) {
	scope, err := NewExactLANScope("192.168.10.12", []string{"192.168.10.12", "192.168.10.45"})
	if err != nil {
		t.Fatal(err)
	}
	tcp := func(value string) *net.TCPAddr { return &net.TCPAddr{IP: net.ParseIP(value)} }
	for _, approved := range []string{"192.168.10.12", "192.168.10.45"} {
		if !scope.Allows(tcp("192.168.10.12"), tcp(approved)) {
			t.Fatal("approved source denied", approved)
		}
	}
	for _, unapproved := range []string{"192.168.10.46", "192.168.11.45", "8.8.8.8", "127.0.0.1", "::1"} {
		if scope.Allows(tcp("192.168.10.12"), tcp(unapproved)) {
			t.Fatal("unapproved source admitted", unapproved)
		}
	}
	if scope.Allows(tcp("192.168.10.13"), tcp("192.168.10.45")) {
		t.Fatal("wrong listener accepted")
	}
}

func TestExactLANScopeRejectsInvalidPeers(t *testing.T) {
	for _, peers := range [][]string{
		nil, {},
		{"192.168.10.45"},
		{"192.168.10.12", "192.168.10.12"},
		{"192.168.10.12", "8.8.8.8"},
		{"192.168.10.12", "127.0.0.1"},
		{"192.168.10.12", "192.168.10.0/24"},
		{"192.168.10.12", "::ffff:192.168.10.45"},
	} {
		if _, err := NewExactLANScope("192.168.10.12", peers); err == nil {
			t.Fatal("invalid peer list accepted", peers)
		}
	}
	if _, err := NewExactLANScope("0.0.0.0", []string{"192.168.10.12"}); err == nil {
		t.Fatal("wildcard listener accepted")
	}
}
