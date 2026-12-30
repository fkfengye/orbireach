package httpapi

import (
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"universalremote/internal/application"
)

func TestP0CatalogNotExposedByLegacyHTTP(t *testing.T) {
	mux := http.NewServeMux()
	New(application.New("test-only", nil), nil).Routes(mux)
	for _, path := range []string{"/api/identity", "/api/trust", "/api/pair", "/api/enrollment", "/api/certificates", "/api/certificate/revoke"} {
		r := httptest.NewRequest(http.MethodPost, path, strings.NewReader("{}"))
		r.Header.Set("Content-Type", "application/json")
		w := httptest.NewRecorder()
		mux.ServeHTTP(w, r)
		if w.Code != http.StatusNotFound {
			t.Fatalf("unverified identity catalog exposed at %s: %d", path, w.Code)
		}
	}
}
