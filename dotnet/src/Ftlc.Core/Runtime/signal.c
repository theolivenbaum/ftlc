// MIT License, see LICENSE
// Copyright (c) 2026 Rysana, Inc.

// The types of <signal.h> and <ucontext.h>, which the original has in src/rt/prelude/c_headers.hpp.

typedef struct ucontext_t ucontext_t;
typedef struct stack_t {
  void* ss_sp;
  int ss_flags;
  size_t ss_size;
} stack_t;
#if defined(__aarch64__)
typedef unsigned long long greg_t;
typedef greg_t gregset_t[34];
typedef struct mcontext_t {
  unsigned long long fault_address;
  unsigned long long regs[31];
  unsigned long long sp;
  unsigned long long pc;
  unsigned long long pstate;
  _Alignas(16) unsigned char __reserved[4096];
} mcontext_t;
struct ucontext_t {
  unsigned long uc_flags;
  ucontext_t* uc_link;
  stack_t uc_stack;
  sigset_t uc_sigmask;
  mcontext_t uc_mcontext;
};
#else
enum { REG_R8, REG_R9, REG_R10, REG_R11, REG_R12, REG_R13, REG_R14, REG_R15, REG_RDI, REG_RSI, REG_RBP, REG_RBX,
       REG_RDX, REG_RAX, REG_RCX, REG_RSP, REG_RIP, REG_EFL, REG_CSGSFS, REG_ERR, REG_TRAPNO, REG_OLDMASK, REG_CR2,
       NGREG };
typedef long long greg_t;
typedef greg_t gregset_t[23];
typedef struct mcontext_t {
  gregset_t gregs;
  void* fpregs;
  unsigned long long __reserved1[8];
} mcontext_t;
struct ucontext_t {
  unsigned long uc_flags;
  ucontext_t* uc_link;
  stack_t uc_stack;
  mcontext_t uc_mcontext;
  sigset_t uc_sigmask;
};
#endif
