#ifndef ORBIREACH_CORE_H
#define ORBIREACH_CORE_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

uint32_t orbireach_core_abi_version(void);
uint8_t orbireach_device_code_valid(uint32_t code);

/* Independent session-budget ABI; it does not grant or restore authorization. */
uint32_t orbireach_session_budget_abi_version(void);
/* phase: 1 requested, 2 accepted; otherwise 0. */
int64_t orbireach_session_cap_ms(uint8_t phase);
uint8_t orbireach_session_request_fresh(int64_t started, int64_t now);
/* Positive milliseconds, or -1 authorization expiry, -2 signaling expiry,
 * -3 invalid clock. All times use the caller's consistent millisecond origin. */
int32_t orbireach_session_remaining_ms(int64_t wall_remaining,
    int64_t monotonic_remaining, int64_t last_fresh, int64_t now);

/* Independent observation decision ABI; check the active lease before calling.
 * phase: 1 requested, 2 accepted; next 0 means invalid/removed snapshot.
 * Both facts are 0 or 1. Returns 1 ignore, 2 keep, 3 reset, 4 shorten;
 * -1 stale, -2 removed, -3 regressed, -4 expired, -5 invalid inputs. */
uint32_t orbireach_session_observation_abi_version(void);
int32_t orbireach_session_observe_decision(uint8_t phase, uint8_t next,
    uint8_t expires_in_future, uint8_t tightens_deadline,
    int64_t started, int64_t last_fresh, int64_t now);

#ifdef __cplusplus
}
#endif

#endif
