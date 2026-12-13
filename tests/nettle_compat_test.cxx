#include <core/PlcNettleCompat.h>
#include <nettle/aes.h>
#include <algorithm>
#include <cassert>
#include <cstdio>

// Known-answer hashes, including SHA-1's 8-byte fingerprint and 16-byte key.
int main() {
  const uint8_t abc[] = {'a','b','c'};
  const uint8_t sha1Expected[] = {0xa9,0x99,0x3e,0x36,0x47,0x06,0x81,0x6a,0xba,0x3e,0x25,0x71,0x78,0x50,0xc2,0x6c,0x9c,0xd0,0xd8,0x9d};
  const uint8_t sha256Expected[] = {0xba,0x78,0x16,0xbf,0x8f,0x01,0xcf,0xea,0x41,0x41,0x40,0xde,0x5d,0xae,0x22,0x23,0xb0,0x03,0x61,0xa3,0x96,0x17,0x7a,0x9c,0xb4,0x10,0xff,0x61,0xf2,0x00,0x15,0xad};
  const uint8_t md5Expected[] = {0x90,0x01,0x50,0x98,0x3c,0xd2,0x4f,0xb0,0xd6,0x96,0x3f,0x7d,0x28,0xe1,0x7f,0x72};
  uint8_t guarded[34];
  for (size_t n : {size_t(8),size_t(16),size_t(20)}) {
    std::fill(guarded,guarded+34,0x5a);
    struct sha1_ctx ctx;
    sha1_init(&ctx); sha1_update(&ctx,3,abc);
    plc_nettle::sha1(&ctx,n,guarded+1);
    assert(std::memcmp(guarded+1,sha1Expected,n)==0);
    assert(guarded[0]==0x5a && std::all_of(guarded+1+n,guarded+34,[](uint8_t b){return b==0x5a;}));
  }
  for (size_t n : {size_t(16),size_t(32)}) {
    std::fill(guarded,guarded+34,0x5a);
    struct sha256_ctx ctx;
    sha256_init(&ctx); sha256_update(&ctx,3,abc);
    plc_nettle::sha256(&ctx,n,guarded+1);
    assert(std::memcmp(guarded+1,sha256Expected,n)==0);
    assert(guarded[0]==0x5a && std::all_of(guarded+1+n,guarded+34,[](uint8_t b){return b==0x5a;}));
  }
  struct md5_ctx md; md5_init(&md); md5_update(&md,3,abc);
  std::fill(guarded,guarded+34,0x5a);
  plc_nettle::md5(&md,guarded+1);
  assert(std::memcmp(guarded+1,md5Expected,16)==0 && guarded[0]==0x5a && guarded[17]==0x5a);
  // EAX roundtrip with full 16-byte tag, both supported AES key sizes.
  uint8_t key[32]={}, nonce[16]={}, enc[3], dec[3], tag[16], verify[16];
#define TEST_EAX(bits) do { \
    struct EAX_CTX(struct aes##bits##_ctx) a,b; \
    EAX_SET_KEY(&a,aes##bits##_set_encrypt_key,aes##bits##_encrypt,key); \
    EAX_SET_KEY(&b,aes##bits##_set_encrypt_key,aes##bits##_encrypt,key); \
    EAX_SET_NONCE(&a,aes##bits##_encrypt,16,nonce); \
    EAX_SET_NONCE(&b,aes##bits##_encrypt,16,nonce); \
    EAX_UPDATE(&a,aes##bits##_encrypt,3,abc); \
    EAX_UPDATE(&b,aes##bits##_encrypt,3,abc); \
    EAX_ENCRYPT(&a,aes##bits##_encrypt,3,enc,abc); \
    EAX_DECRYPT(&b,aes##bits##_encrypt,3,dec,enc); \
    PLC_EAX_DIGEST(&a,aes##bits##_encrypt,tag); \
    PLC_EAX_DIGEST(&b,aes##bits##_encrypt,verify); \
    assert(std::memcmp(abc,dec,3)==0 && std::memcmp(tag,verify,16)==0); \
  } while(0)
  TEST_EAX(128); TEST_EAX(256);
  std::printf("Nettle API %d: known hashes, guard bytes, AES128/256 EAX PASS\n",NETTLE_VERSION_MAJOR);
}
