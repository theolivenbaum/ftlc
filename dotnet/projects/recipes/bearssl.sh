# BearSSL: TLS and cryptography; its known answers
S=$SRC/bearssl
build() { objects CC "-I$S/inc -I$S/src -DBR_AES_X86NI=0 -DBR_SSE2=0 -DBR_RDRAND=0" $(find $S/src -name '*.c'); mv o lib; $CC $OPT -I$S/inc -I$S/src $S/test/test_crypto.c lib/*.o -o main; $CC $OPT -I$S/inc -I$S/src $S/test/test_x509.c lib/*.o -o x509; $CC $OPT -I$S/inc -I$S/src $S/test/test_speed.c lib/*.o -o speed; }
check() { ./main > crypto.log 2>&1 || { tail -2 crypto.log >&2; return 1; }; tr '.' '\n' < crypto.log | grep -v '^ *$' | sha256sum; ln -sfn $S/test .; ./x509 | sha256sum; }
bench() { time_of ciphers './main AES_ct64 DES_ct ChaCha20_ct Poly1305_ctmul SHA256 SHA512 GHASH_ctmul64 > /dev/null'; time_of public-keys './main EC_prime_i31 EC_c25519_m62 ECDSA_i31 RSA_i31 > /dev/null'; }
