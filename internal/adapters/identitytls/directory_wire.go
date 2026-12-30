package identitytls

import (
	"bytes"
	"encoding/binary"
	"encoding/json"
	"io"
	"universalremote/internal/domain"
	"universalremote/internal/ports"
)

const directoryOp byte = 0x44
const maxDirectoryRequest = 131072
const maxDirectoryResponse = 262144

func writeDirectoryFrame(w io.Writer, value any, max int) error {
	raw, e := json.Marshal(value)
	if e != nil || len(raw) == 0 || len(raw) > max {
		return domain.ErrInvalid
	}
	data := make([]byte, 4+len(raw))
	binary.BigEndian.PutUint32(data, uint32(len(raw)))
	copy(data[4:], raw)
	n, e := w.Write(data)
	if e == nil && n != len(data) {
		return io.ErrShortWrite
	}
	return e
}
func readDirectoryFrame(r io.Reader, value any, max int) error {
	var header [4]byte
	if _, e := io.ReadFull(r, header[:]); e != nil {
		return e
	}
	n := binary.BigEndian.Uint32(header[:])
	if n == 0 || n > uint32(max) {
		return domain.ErrInvalid
	}
	raw := make([]byte, n)
	if _, e := io.ReadFull(r, raw); e != nil {
		return e
	}
	if e := json.Unmarshal(raw, value); e != nil {
		return e
	}
	// Typed canonical JSON excludes duplicate, unknown or ambiguous aliases.
	canonical, e := json.Marshal(value)
	if e != nil || !bytes.Equal(raw, canonical) {
		return domain.ErrInvalid
	}
	return nil
}
func exchangeDirectory(transport io.ReadWriter, command ports.DirectoryCommand, identity string) (ports.DirectoryResponse, error) {
	var response ports.DirectoryResponse
	if !command.Valid() {
		return response, domain.ErrInvalid
	}
	n, e := transport.Write([]byte{directoryOp})
	if e != nil {
		return response, e
	}
	if n != 1 {
		return response, io.ErrShortWrite
	}
	if e = writeDirectoryFrame(transport, command, maxDirectoryRequest); e != nil {
		return response, e
	}
	if e = readDirectoryFrame(transport, &response, maxDirectoryResponse); e != nil {
		return response, e
	}
	if response.Operation != command.Op || !response.Valid(identity) {
		return ports.DirectoryResponse{}, domain.ErrUnauthorized
	}
	return response, nil
}
