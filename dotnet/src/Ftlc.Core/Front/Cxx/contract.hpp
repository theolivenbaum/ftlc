// Contract assertions (CxxContract.cs), and __ftl_contract_stop, which nothing in the library itself names.
//@section contracts
// The checks as code: read where a contract is, like the bodies in coroutine.hpp. __builtin_ftl_contract() is the predicate,
// __builtin_ftl_broken(mode) what the evaluation semantic says about a violation.
template <class> void __ftl_contract_plain() {
  if (!__builtin_ftl_contract()) __builtin_ftl_broken(1);
}
template <class> void __ftl_contract_try() {
  bool __ok;
  try {
    __ok = __builtin_ftl_contract();
  } catch (...) {
    __ok = true;
    __builtin_ftl_broken(2);
  }
  if (!__ok) __builtin_ftl_broken(1);
}
