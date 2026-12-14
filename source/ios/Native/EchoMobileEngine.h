#ifndef ECHO_MOBILE_ENGINE_H
#define ECHO_MOBILE_ENGINE_H
#include <stdint.h>

// Handles are owned by one Swift engine. Cancel, poll to completion, then release.
// Never release a running handle or use it after echo_mobile_release returns zero.
int32_t echo_mobile_version(void);
intptr_t echo_mobile_create(const uint8_t *json, int32_t length);
int32_t echo_mobile_status(intptr_t handle, uint8_t *destination, int32_t capacity);
int32_t echo_mobile_pause(intptr_t handle, int32_t paused);
int32_t echo_mobile_set_duty(intptr_t handle, int32_t percent);
int32_t echo_mobile_cancel(intptr_t handle);
int32_t echo_mobile_release(intptr_t handle);
// Guidance handles belong to one serial camera queue. Grayscale input is width*height bytes.
// All calls, including release, must be serialized. Destination must hold at least 8192 bytes.
intptr_t echo_guidance_create(void);
int32_t echo_guidance_analyze(intptr_t handle, const uint8_t *gray, int32_t width, int32_t height,
                            int32_t saveReference, uint8_t *destination, int32_t capacity);
void echo_guidance_release(intptr_t handle);
// Read-only photo subset preview. Run off the UI thread. Returns -2 on the 60-second deadline.
int32_t echo_photo_subset_plan(const uint8_t *json, int32_t length, uint8_t *destination, int32_t capacity);
#endif
