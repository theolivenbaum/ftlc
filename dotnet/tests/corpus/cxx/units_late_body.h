struct Str { const char* p; Str(const char* s); Str(const Str&) = default; };
struct Has { explicit Has(const Str& s); Str s; };
struct Data { struct In { Has h; bool b; In(const Str& s) : h(s), b(false) {} const char* get() const { return h.s.p; } }; In in; Data(int, const In& i); };
struct Builder : Data { Builder(int k, const Str& s = ""); int a = 1; };
