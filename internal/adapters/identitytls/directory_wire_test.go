package identitytls

import (
	"bytes"
	"encoding/binary"
	"testing"
	"universalremote/internal/ports"
)

func TestDirectoryFrameBoundedCanonical(t *testing.T) {
	var buf bytes.Buffer
	cmd := ports.DirectoryCommand{Op: "list"}
	if e := writeDirectoryFrame(&buf, cmd, maxDirectoryRequest); e != nil {
		t.Fatal(e)
	}
	var got ports.DirectoryCommand
	if e := readDirectoryFrame(&buf, &got, maxDirectoryRequest); e != nil || got != cmd {
		t.Fatal(got, e)
	}
	for _, raw := range []string{`{"op":"list","op":"approve"}`, `{"op":"list","other":true}`, `{"OP":"list"}`, `{"op":"list"} {}`} {
		buf.Reset()
		binary.Write(&buf, binary.BigEndian, uint32(len(raw)))
		buf.WriteString(raw)
		if e := readDirectoryFrame(&buf, &got, maxDirectoryRequest); e == nil {
			t.Fatal("malformed accepted", raw)
		}
	}
	buf.Reset()
	binary.Write(&buf, binary.BigEndian, uint32(maxDirectoryRequest+1))
	if e := readDirectoryFrame(&buf, &got, maxDirectoryRequest); e == nil {
		t.Fatal("oversize accepted")
	}
}
