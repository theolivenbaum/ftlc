namespace Ftlc.Data;

public sealed partial class Re
{
    /// <summary>What the matchers call: the text of the original (plugins/regex/re.cpp).</summary>
    private const string Text = """
        namespace re {
        struct Found {
            std::size_t begin = 0, end = 0;
            std::string_view text;
            bool found = false;
            explicit operator bool() const { return found; }
        };
        template <std::size_t N> struct Groups {
            std::string_view g[N];
            bool found = false;
            explicit operator bool() const { return found; }
            std::string_view operator[](std::size_t k) const { return g[k]; }
            static constexpr std::size_t size() { return N; }
            const std::string_view* begin() const { return g; }
            const std::string_view* end() const { return g + N; }
        };
        struct Bt {
            struct Job { unsigned pc; long pos; long undo; };
            const unsigned char *__re_b, *__re_e, *__re_s, *__re_m;
            long* __re_caps;
            std::size_t len, words;
            unsigned long long local_seen[32];
            unsigned long long* seen_;
            Job local[64];
            Job* stack = local;
            std::size_t top = 0, cap = 64;
            Bt(const unsigned char* b0, const unsigned char* e0, const unsigned char* s0, const unsigned char* m0, long* c,
               std::size_t splits)
                : __re_b(b0), __re_e(e0), __re_s(s0), __re_m(m0), __re_caps(c), len(static_cast<std::size_t>(m0 - s0) + 1),
                  words((splits * len + 63) / 64) {
                seen_ = words <= 32 ? local_seen : new unsigned long long[words];
                for (std::size_t k = 0; k < words; ++k) seen_[k] = 0;
            }
            ~Bt() {
                if (seen_ != local_seen) delete[] seen_;
                if (stack != local) delete[] stack;
            }
            Bt(const Bt&) = delete;
            Bt& operator=(const Bt&) = delete;
            bool __re_seen(unsigned k, const unsigned char* p) {
                std::size_t bit = k * len + static_cast<std::size_t>(p - __re_s);
                unsigned long long& w = seen_[bit / 64];
                unsigned long long mask = 1ULL << (bit % 64);
                if (w & mask) return true;
                w |= mask;
                return false;
            }
            void push(Job j) {
                if (top == cap) {
                    Job* bigger = new Job[cap * 2];
                    for (std::size_t k = 0; k < top; ++k) bigger[k] = stack[k];
                    if (stack != local) delete[] stack;
                    stack = bigger, cap *= 2;
                }
                stack[top++] = j;
            }
            void __re_alt(unsigned pc, const unsigned char* p) { push(Job{pc, p - __re_b, -1}); }
            void __re_save(unsigned slot, const unsigned char* p) {
                push(Job{0, __re_caps[slot], static_cast<long>(slot)});
                __re_caps[slot] = p - __re_b;
            }
            bool __re_pop(unsigned& pc, const unsigned char*& p) {
                while (top) {
                    Job j = stack[--top];
                    if (j.undo >= 0) {
                        __re_caps[j.undo] = j.pos;
                        continue;
                    }
                    pc = j.pc, p = __re_b + j.pos;
                    return true;
                }
                return false;
            }
        };
        inline const unsigned char* skip_to(const unsigned char* p, const unsigned char* e, unsigned char c) {
            std::size_t k = std::string_view(reinterpret_cast<const char*>(p), static_cast<std::size_t>(e - p)).find(static_cast<char>(c));
            return k == std::string_view::npos ? nullptr : p + k;
        }
        inline const unsigned char* skip_to_any(const unsigned char* p, const unsigned char* e, unsigned char a, unsigned char b,
                                                unsigned char c) {
            const char set[3] = {static_cast<char>(a), static_cast<char>(b), static_cast<char>(c)};
            std::size_t k = std::string_view(reinterpret_cast<const char*>(p), static_cast<std::size_t>(e - p))
                                .find_first_of(std::string_view(set, 3));
            return k == std::string_view::npos ? nullptr : p + k;
        }
        inline const unsigned char* skip_lit(const unsigned char* p, const unsigned char* e, const char* lit, std::size_t n) {
            std::size_t k = std::string_view(reinterpret_cast<const char*>(p), static_cast<std::size_t>(e - p))
                                .find(std::string_view(lit, n));
            return k == std::string_view::npos ? nullptr : p + k;
        }
        inline const unsigned char* run_to(const unsigned char* p, const unsigned char* e, unsigned char c) {
            for (int k = 0; k < 8; ++k, ++p)
                if (p == e || *p == c) return p;
            const unsigned char* q = skip_to(p, e, c);
            return q ? q : e;
        }
        struct Hit {
            const unsigned char *b = nullptr, *e = nullptr;
        };
        struct Dead {
            const unsigned char* b;
            std::size_t states, words, limit, work = 0;
            unsigned long long* __re_bits = nullptr;
            Dead(const unsigned char* b0, const unsigned char* e0, std::size_t n)
                : b(b0), states(n), words((n * (static_cast<std::size_t>(e0 - b0) / 32 + 1) + 63) / 64),
                  limit(8192 + 2 * words) {}
            ~Dead() { delete[] __re_bits; }
            Dead(const Dead&) = delete;
            Dead& operator=(const Dead&) = delete;
            [[gnu::noinline]] void __re_failed(const unsigned char* from, const unsigned char* end) {
                if (end - from <= 32 || __re_bits) return;
                work += static_cast<std::size_t>(end - from);
                if (work > limit + 8 * static_cast<std::size_t>(from - b)) __re_bits = new unsigned long long[words]();
            }
            [[gnu::noinline]] bool __re_seen(unsigned k, const unsigned char* p) {
                std::size_t at = static_cast<std::size_t>(p - b);
                if (at % 32) return false;
                std::size_t bit = at / 32 * states + k;
                unsigned long long &w = __re_bits[bit / 64], mask = 1ULL << (bit % 64);
                if (w & mask) return true;
                w |= mask;
                return false;
            }
        };
        template <bool Back>
        const unsigned char* table_dfa(const unsigned char* cls, const short* next, const unsigned char* flags, unsigned k,
                                       int s0, int s1, const unsigned char* p, const unsigned char* end, bool bol, bool z,
                                       const unsigned* skips = nullptr, Dead* dead = nullptr) {
            const unsigned char* m = nullptr;
            const unsigned char* from = p;
            const bool record = dead && dead->__re_bits;
            for (int s = bol ? s0 : s1; s >= 0;) {
                unsigned f = flags[s];
                if (f & 4) return p;
                if (f & 1) m = p;
                if (!Back && (f & 8) && p != end && !record) {
                    unsigned w = skips[s];
                    const unsigned char* q =
                        (w & 255) == 1 ? skip_to(p, end, static_cast<unsigned char>(w >> 8))
                                       : skip_to_any(p, end, static_cast<unsigned char>(w >> 8),
                                                     static_cast<unsigned char>(w >> 16), static_cast<unsigned char>(w >> 24));
                    p = q ? q : end;
                }
                if (p == end) {
                    if (dead) dead->__re_failed(from, p);
                    return (f & 1) || ((f & 2) && z) ? p : m;
                }
                if (!Back && (f & 16) && record && !m && dead->__re_seen(static_cast<unsigned>(s), p)) return nullptr;
                unsigned c = Back ? *--p : *p++;
                s = next[static_cast<unsigned>(s) * k + cls[c]];
            }
            if (dead) dead->__re_failed(from, p);
            return m;
        }
        template <class R> struct All {
            const R* r;
            std::string_view s;
            struct It {
                const R* r;
                std::string_view s;
                Found f;
                Found operator*() const { return f; }
                It& operator++() {
                    std::size_t at = f.end > f.begin ? f.end : f.end + 1;
                    f = at <= s.size() ? r->search(s, at) : Found{};
                    return *this;
                }
                bool operator!=(const It&) const { return f.found; }
            };
            It begin() const { return It{r, s, r->search(s)}; }
            It end() const { return It{r, s, Found{}}; }
        };
        template <std::size_t N, std::size_t Slots, std::size_t Splits, int Mode, class Whole, class First, class Caps>
        struct Regex {
            static constexpr bool Linear = Mode != 0, OnePass = Mode == 2;
            Whole whole_;
            First first_;
            Caps caps_;
            unsigned dfa_states = 0;
            unsigned char skip_n = 0, skip_a = 0, skip_b = 0, skip_c = 0;
            static constexpr std::size_t groups = N;
            static const unsigned char* bytes(std::string_view s) {
                return reinterpret_cast<const unsigned char*>(s.data() ? s.data() : "");
            }
            bool match(std::string_view s) const {
                const unsigned char* b = bytes(s);
                if constexpr (Linear) return whole_(b + s.size(), b, true, true) == b;
                else return whole_(b, b + s.size()) != nullptr;
            }
            Found search(std::string_view s, std::size_t from = 0) const {
                const unsigned char *b = bytes(s), *e = b + s.size();
                auto found = [&](const unsigned char* begin, const unsigned char* end) {
                    std::size_t i = static_cast<std::size_t>(begin - b), j = static_cast<std::size_t>(end - b);
                    return Found{i, j, s.substr(i, j - i), true};
                };
                if (from > s.size()) return Found{};
                if constexpr (OnePass) {
                    Hit h = first_(b + from, e, from == 0);
                    return h.e ? found(h.b, h.e) : Found{};
                } else if constexpr (Linear) {
                    const unsigned char* m = first_(b + from, e, from == 0);
                    return m ? found(whole_(m, b + from, m == e, from == 0), m) : Found{};
                } else {
                    Dead dead(b + from, e, dfa_states);
                    for (std::size_t i = from; i <= s.size(); ++i) {
                        if (skip_n) {
                            const unsigned char* q =
                                skip_n == 1 ? skip_to(b + i, e, skip_a) : skip_to_any(b + i, e, skip_a, skip_b, skip_c);
                            if (!q) return Found{};
                            i = static_cast<std::size_t>(q - b);
                        }
                        if (const unsigned char* m = first_(b + i, e, i == 0, dead)) return found(b + i, m);
                    }
                    return Found{};
                }
            }
            All<Regex> find_all(std::string_view s) const { return All<Regex>{this, s}; }
            std::size_t count(std::string_view s) const {
                std::size_t n = 0;
                for (Found f : find_all(s)) n += f.found;
                return n;
            }
            Groups<N> groups_at(std::string_view s, std::size_t begin, std::size_t end) const {
                Groups<N> out;
                const unsigned char* b = bytes(s);
                long caps[Slots];
                for (long& c : caps) c = -1;
                Bt t(b, b + s.size(), b + begin, b + end, caps, Splits);
                if (!caps_(t)) return out;
                out.found = true;
                caps[0] = static_cast<long>(begin), caps[1] = static_cast<long>(end);
                for (std::size_t k = 0; k < N; ++k)
                    if (caps[2 * k] >= 0 && caps[2 * k + 1] >= 0)
                        out.g[k] = s.substr(static_cast<std::size_t>(caps[2 * k]),
                                            static_cast<std::size_t>(caps[2 * k + 1] - caps[2 * k]));
                return out;
            }
            Groups<N> match_groups(std::string_view s) const {
                return match(s) ? groups_at(s, 0, s.size()) : Groups<N>{};
            }
            Groups<N> search_groups(std::string_view s, std::size_t from = 0) const {
                Found f = search(s, from);
                return f ? groups_at(s, f.begin, f.end) : Groups<N>{};
            }
        };
        template <std::size_t N, std::size_t Slots, std::size_t Splits, int Mode, class Whole, class First, class Caps>
        constexpr Regex<N, Slots, Splits, Mode, Whole, First, Caps> make(Whole a, First b, Caps c, unsigned states = 0,
                                                                         unsigned char skip_n = 0, unsigned char sa = 0,
                                                                         unsigned char sb = 0, unsigned char sc = 0) {
            return Regex<N, Slots, Splits, Mode, Whole, First, Caps>{a, b, c, states, skip_n, sa, sb, sc};
        }
        }
        """;
}
