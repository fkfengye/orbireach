package ports

import (
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"testing"
	"universalremote/internal/domain"
)

func sharedSDP(t *testing.T, value string) string {
	t.Helper()
	for _, pattern := range []struct{ prefix, char string }{{"@ascii:", "x"}, {"@han:", "中"}} {
		if strings.HasPrefix(value, pattern.prefix) {
			count, err := strconv.Atoi(strings.TrimPrefix(value, pattern.prefix))
			if err != nil || count < 0 || count > 60000 {
				t.Fatalf("invalid fixture repeat: %q", value)
			}
			return "v=0" + strings.Repeat(pattern.char, count)
		}
	}
	return value
}

func TestSharedDirectoryV1(t *testing.T) {
	data, err := os.ReadFile(filepath.Join("..", "..", "..", "..", "tests", "contracts", "directory-v1.tsv"))
	if err != nil {
		t.Fatal(err)
	}
	devices, commands := 0, 0
	for _, line := range strings.Split(string(data), "\n") {
		line = strings.TrimSuffix(line, "\r")
		if line == "" || strings.HasPrefix(line, "#") {
			continue
		}
		row := strings.Split(line, "\t")
		for i, cell := range row {
			if cell == "~" {
				row[i] = ""
			}
		}
		if row[0] == "device" {
			devices++
			if len(row) != 4 {
				t.Fatal("device fixture columns")
			}
			t.Run(row[1], func(t *testing.T) {
				if domain.ValidDeviceCode(row[3]) != (row[2] == "1") {
					t.Fatal("device-code contract mismatch")
				}
			})
			continue
		}
		if row[0] != "command" || len(row) != 12 {
			t.Fatal("command fixture columns")
		}
		commands++
		t.Run(row[1], func(t *testing.T) {
			c := DirectoryCommand{Op: row[5], PeerID: row[6], Fingerprint: row[7], ProposalID: row[8],
				SessionID: row[9], SignalKind: row[10], SDP: sharedSDP(t, row[11])}
			if c.Valid() != (row[2] == "1") {
				t.Fatal("wire contract mismatch")
			}
		})
	}
	if devices != 16 || commands != 38 {
		t.Fatalf("unexpected fixture totals %d/%d", devices, commands)
	}
}
