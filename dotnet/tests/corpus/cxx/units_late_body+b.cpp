#include "units_late_body.h"
Str::Str(const char* s) : p(s) {}
Has::Has(const Str& s) : s(s) {}
Data::Data(int, const In& i) : in(i) {}
Builder::Builder(int k, const Str& s) : Data(k, s) {}
