/* SPDX-License-Identifier: MIT
 * Copyright (c) 2026 Kanakkupilla contributors.
 * Implements LibTomCrypt's public rng_get_bytes ABI using OS entropy only.
 * Its upstream clock-jitter fallback is deliberately excluded from the build.
 */
#include "tomcrypt.h"

#if defined(_WIN32)
#include <windows.h>
#include <bcrypt.h>
#elif defined(__linux__)
#include <errno.h>
#include <sys/random.h>
#else
#error "Use the upstream CommonCrypto provider on Apple platforms."
#endif

#define KANAKKUPILLA_MAX_ENTROPY_BYTES 4096UL
#define KANAKKUPILLA_ENTROPY_CHUNK_BYTES 256UL
#define KANAKKUPILLA_MAX_INTERRUPTS 16U

static void clear_entropy(unsigned char *buffer, unsigned long length)
{
    volatile unsigned char *bytes = buffer;
    while (length-- != 0) *bytes++ = 0;
}

unsigned long rng_get_bytes(unsigned char *out, unsigned long outlen,
                            void (*callback)(void))
{
    unsigned long offset = 0;
    unsigned int interrupts = 0;
    (void)callback;
    if (out == NULL || outlen == 0 || outlen > KANAKKUPILLA_MAX_ENTROPY_BYTES)
        return 0;

    while (offset < outlen) {
        unsigned long remaining = outlen - offset;
        unsigned long chunk = remaining < KANAKKUPILLA_ENTROPY_CHUNK_BYTES
            ? remaining : KANAKKUPILLA_ENTROPY_CHUNK_BYTES;
#if defined(_WIN32)
        NTSTATUS status = BCryptGenRandom(NULL, out + offset, (ULONG)chunk,
                                          BCRYPT_USE_SYSTEM_PREFERRED_RNG);
        if (status != 0) goto failed;
        offset += chunk;
#else
        /* An unready entropy pool fails rather than blocking or falling back. */
        ssize_t count = getrandom(out + offset, (size_t)chunk, GRND_NONBLOCK);
        if (count < 0 && errno == EINTR) {
            if (++interrupts > KANAKKUPILLA_MAX_INTERRUPTS) goto failed;
            continue;
        }
        if (count <= 0 || (unsigned long)count > chunk) goto failed;
        offset += (unsigned long)count;
#endif
    }
    return outlen;

failed:
    clear_entropy(out, outlen);
    return 0;
}
