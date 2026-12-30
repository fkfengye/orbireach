package ports

// StatusConnection is a transport-owned lease for an authenticated read-only
// status channel. Check returns no device or session data, and never consumes
// queued events. Close retires the exact connection.
type StatusConnection interface {
	Check() error
	Close()
}
type StatusConnectionBinder interface {
	BindStatusConnection(VerifiedPeerProof) (StatusConnection, error)
}
