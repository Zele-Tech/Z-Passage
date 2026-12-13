// SPDX-License-Identifier: GPL-2.0-or-later
// Z-Passage contribution by Zele-Tech (2026); notice added 2026-12-02.
// Compatibility adapter for Nettle 3.x and 4.x. Preserve protocol digest lengths.
#ifndef PLC_NETTLE_COMPAT_H
#define PLC_NETTLE_COMPAT_H
#include <nettle/version.h>
#include <nettle/sha1.h>
#include <nettle/sha2.h>
#include <nettle/md5.h>
#include <nettle/eax.h>
#include <cstring>
#include <stdexcept>

namespace plc_nettle {
inline void sha1(struct sha1_ctx* ctx, size_t length, uint8_t* dst)
{
  if (length > SHA1_DIGEST_SIZE) throw std::length_error("SHA1 digest length");
#if NETTLE_VERSION_MAJOR >= 4
  uint8_t full[SHA1_DIGEST_SIZE];
  sha1_digest(ctx, full);
  std::memcpy(dst, full, length);
#else
  sha1_digest(ctx, length, dst);
#endif
}
inline void sha256(struct sha256_ctx* ctx, size_t length, uint8_t* dst)
{
  if (length > SHA256_DIGEST_SIZE) throw std::length_error("SHA256 digest length");
#if NETTLE_VERSION_MAJOR >= 4
  uint8_t full[SHA256_DIGEST_SIZE];
  sha256_digest(ctx, full);
  std::memcpy(dst, full, length);
#else
  sha256_digest(ctx, length, dst);
#endif
}
inline void md5(struct md5_ctx* ctx, uint8_t* dst)
{
#if NETTLE_VERSION_MAJOR >= 4
  md5_digest(ctx, dst);
#else
  md5_digest(ctx, MD5_DIGEST_SIZE, dst);
#endif
}
}

// TigerVNC always uses the full 16-byte EAX authentication tag.
#if NETTLE_VERSION_MAJOR >= 4
#define PLC_EAX_DIGEST(ctx, encrypt, dst) EAX_DIGEST(ctx, encrypt, dst)
#else
#define PLC_EAX_DIGEST(ctx, encrypt, dst) EAX_DIGEST(ctx, encrypt, 16, dst)
#endif
#endif
