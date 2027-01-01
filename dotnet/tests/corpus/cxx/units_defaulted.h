#pragma once
struct T { T(); T(const T&); virtual ~T(); T& operator=(const T&); int a = 1; };
struct M { M(M&&) noexcept; M& operator=(M&&) noexcept; M(); int* p; };
