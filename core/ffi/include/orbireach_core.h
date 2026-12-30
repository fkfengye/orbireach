#ifndef ORBIREACH_CORE_H
#define ORBIREACH_CORE_H

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

uint32_t orbireach_core_abi_version(void);
uint8_t orbireach_device_code_valid(uint32_t code);

#ifdef __cplusplus
}
#endif

#endif
