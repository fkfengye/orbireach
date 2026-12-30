package main

import (
	"strings"
	"testing"
)

func TestDecodeProfileRejectsAmbiguousInput(t *testing.T) {
	valid := `{"route":"127.0.0.1","port":443,"serviceName":"orbireach.test","rootDER":"AAAA"}`
	p, e := decodeProfile(strings.NewReader(valid))
	if e != nil || p.Route != "127.0.0.1" || p.Port != 443 || p.ServiceName != "orbireach.test" || len(p.RootDER) != 3 {
		t.Fatal(p, e)
	}
	for _, raw := range []string{
		strings.Replace(valid, `"port":443`, `"port":443,"port":123`, 1),
		strings.Replace(valid, `"route"`, `"Route"`, 1),
		strings.Replace(valid, `"rootDER":"AAAA"`, `"rootDER":"AAAA","token":"secret"`, 1),
		strings.Replace(valid, `"rootDER":"AAAA",`, `"unused":8,`, 1) + "{}",
		`{"route":"127.0.0.1","port":443,"serviceName":"orbireach.test"}`,
		strings.Repeat("a", 16385),
	} {
		if _, e = decodeProfile(strings.NewReader(raw)); e == nil {
			t.Fatal("accepted ambiguous input")
		}
	}
}
