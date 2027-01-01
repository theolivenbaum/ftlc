#include "units_defaulted.h"
T::T() = default;
T::T(const T&) = default;
T::~T() = default;
T& T::operator=(const T&) = default;
M::M(M&&) noexcept = default;
M& M::operator=(M&&) noexcept = default;
static int x = 7;
M::M() : p(&x) {}
