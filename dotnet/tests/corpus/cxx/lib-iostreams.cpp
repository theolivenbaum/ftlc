// fstream, sstream, iomanip, locale, stream buffers and iterators.
#include <cstdio>
#include <fstream>
#include <iomanip>
#include <iostream>
#include <iterator>
#include <locale>
#include <spanstream>
#include <sstream>
#include <string>
#include <syncstream>
#include <vector>

struct Thousands : std::numpunct<char> {
    char do_thousands_sep() const override { return '.'; }
    char do_decimal_point() const override { return ','; }
    std::string do_grouping() const override { return "\3"; }
    std::string do_truename() const override { return "ja"; }
    std::string do_falsename() const override { return "nein"; }
};
struct UpperBuf : std::streambuf {
    std::string out;
    int overflow(int c) override { if (c != EOF) out += char(std::toupper(c)); return c; }
    std::streamsize xsputn(const char* s, std::streamsize n) override { for (auto i = 0; i < n; i++) overflow(s[i]); return n; }
};
struct CharSource : std::streambuf {
    char c = 'a', b[1];
    int underflow() override { if (c > 'e') return EOF; b[0] = c++; setg(b, b, b + 1); return (unsigned char)b[0]; }
};
struct Vec { double x, y; };
std::ostream& operator<<(std::ostream& o, const Vec& v) { std::ostringstream s; s.flags(o.flags()); s.precision(o.precision()); s << '(' << v.x << ',' << v.y << ')'; return o << s.str(); }
std::istream& operator>>(std::istream& i, Vec& v) { char a, b, c; if (i >> a >> v.x >> b >> v.y >> c && (a != '(' || b != ',' || c != ')')) i.setstate(std::ios::failbit); return i; }
std::ostream& tab(std::ostream& o) { return o << '\t'; }
static int slot = std::ios_base::xalloc();

int main() {
    std::cout << std::setw(8) << 42 << '|' << std::left << std::setw(8) << 42 << '|' << std::internal << std::setw(8) << -42 << '|' << std::right << std::setfill('0') << std::setw(6) << 7 << std::setfill(' ') << '\n';
    std::cout << std::hex << 255 << ' ' << std::showbase << 255 << ' ' << std::uppercase << 255 << ' ' << std::oct << 8 << std::dec << std::noshowbase << std::nouppercase << ' ' << std::setbase(16) << 17 << std::setbase(10) << ' ' << std::showpos << 5 << std::noshowpos << '\n';
    std::cout << 3.14159265 << ' ' << std::setprecision(3) << 3.14159265 << ' ' << std::fixed << 3.14159265 << ' ' << std::scientific << 31415.9265 << ' ' << std::hexfloat << 1.5 << std::defaultfloat << ' ' << std::showpoint << 2.0 << std::noshowpoint << std::setprecision(6) << ' ' << 1e10 << ' ' << 1e-5 << ' ' << 100000.0 << ' ' << 1000000.0 << '\n';
    std::cout << true << ' ' << std::boolalpha << true << std::noboolalpha << ' ' << 'c' << ' ' << (int)'c' << ' ' << (const void*)nullptr << ' ' << std::quoted("say \"hi\"") << ' ' << Vec{1, 2.5} << tab << std::setiosflags(std::ios::hex) << std::resetiosflags(std::ios::dec) << 16 << std::dec << '\n';
    std::cout << std::setw(5) << "ab" << std::setw(5) << std::string("cd") << std::setw(3) << 'x' << std::setw(2) << "long" << '\n';

    std::ostringstream os; os << "x=" << 1 << ' ' << 2.5f; os.str("reset"); os << "!"; std::cout << os.str() << ' ' << os.tellp() << '\n';
    std::ostringstream ate("abc", std::ios::ate); ate << "def"; std::cout << ate.str() << ' ' << std::move(ate).str() << '\n';
    std::istringstream is("12 0x1f 017 3.5e2 word true  \n next line\nlast"); int a, b, c; double d; std::string w; bool t;
    is >> a >> std::hex >> b >> std::oct >> c >> std::dec >> d >> w >> std::boolalpha >> t; std::cout << a << ' ' << b << ' ' << c << ' ' << d << ' ' << w << ' ' << t << '\n';
    std::string line; std::getline(is, line); std::getline(is >> std::ws, line); std::cout << '[' << line << ']'; std::getline(is, line, 's'); std::cout << '[' << line << ']' << is.eof() << is.fail(); is >> line; std::cout << line << is.eof() << !is << '\n';
    std::istringstream bad("abc 99999999999 7"); int n = 5; bad >> n; std::cout << n << bad.fail() << bad.bad(); bad.clear(); bad >> w >> n; std::cout << ' ' << n << bad.fail(); bad.clear(); bad >> n; std::cout << ' ' << n << bad.good() << bad.eof() << bad.rdstate() << '\n';
    std::istringstream cs("hello world\nmore"); char buf[16]; cs.get(buf, 4); std::cout << buf << cs.gcount(); cs.ignore(2); std::cout << char(cs.peek()) << char(cs.get()); cs.unget(); cs.putback(' '); cs.getline(buf, 16); std::cout << buf << cs.gcount() << cs.tellg(); cs.seekg(-2, std::ios::end); cs.read(buf, 5); std::cout << std::string(buf, cs.gcount()) << cs.eof() << '\n';
    std::istringstream vs("(1,2) (3,4) (5;6)"); Vec v; while (vs >> v) std::cout << v; std::cout << vs.fail() << '\n';
    std::istringstream nums("1 2 3 4"); std::vector<int> l{std::istream_iterator<int>(nums), {}}; std::copy(l.rbegin(), l.rend(), std::ostream_iterator<int>(std::cout, ", ")); std::cout << '\n';
    std::istringstream raw("a b\nc"); std::string all{std::istreambuf_iterator<char>(raw), {}}; std::cout << all.size() << '\n';
    std::istringstream w2("abcdef gh"); w2 >> std::setw(3) >> w; std::cout << w; w2 >> std::noskipws >> buf[0] >> std::skipws; std::cout << buf[0]; w2 >> w; std::cout << w; char q; w2 >> std::noskipws >> q; std::cout << '[' << q << "]\n";
    std::istringstream qs("\"a \\\"b\\\" c\" plain"); qs >> std::quoted(w); std::cout << w; qs >> std::quoted(w); std::cout << '|' << w << '\n';

    std::locale loc(std::locale(), new Thousands); std::ostringstream ls; ls.imbue(loc); ls << 1234567 << ' ' << 1234.5 << ' ' << std::boolalpha << true << ' ' << 12; std::cout << ls.str() << '\n';
    std::istringstream li("1.234.567 3,25"); li.imbue(loc); long big; li >> big >> d; std::cout << big << ' ' << d << '\n';
    std::cout << std::locale::classic().name() << std::use_facet<std::numpunct<char>>(std::locale::classic()).decimal_point() << std::toupper('q', std::locale()) << std::isalpha('1', std::locale()) << std::has_facet<std::ctype<char>>(loc) << '\n';
    std::tm tm{}; std::istringstream ts("2024-02-29 13:04:05"); ts >> std::get_time(&tm, "%Y-%m-%d %H:%M:%S"); std::cout << tm.tm_year << ' ' << tm.tm_mon << ' ' << tm.tm_mday << ' ' << std::put_time(&tm, "%d/%m/%Y %H.%M") << '\n';

    UpperBuf ub; std::ostream uo(&ub); uo << "shout " << 12 << std::flush; std::cout << ub.out << '\n'; CharSource src; std::istream si(&src); while (si.get(q)) std::cout << q; std::cout << '\n';
    auto* old = std::cout.rdbuf(&ub); std::cout << " captured"; std::cout.rdbuf(old); std::cout << ub.out << '\n';
    std::cout.iword(slot) = 77; std::ostringstream cp; cp.copyfmt(std::cout); std::cout << cp.iword(slot) << '\n';
    try { std::istringstream ex("x"); ex.exceptions(std::ios::failbit); ex >> n; } catch (const std::ios_base::failure& e) { std::cout << "failure " << (e.code() == std::io_errc::stream) << '\n'; }

    const char* name = "/tmp/ftlc-lib-iostreams.txt";
    { std::ofstream f(name); f << "line one\nline two\n" << 3.25 << '\n'; std::cout << f.is_open() << f.good() << '\n'; }
    { std::ofstream f(name, std::ios::app); f << "appended\n"; }
    { std::ifstream f(name); int k = 0; while (std::getline(f, line)) std::cout << ++k << ':' << line << '\n'; std::cout << f.eof() << '\n'; f.clear(); f.seekg(5); f >> w; std::cout << w << f.tellg() << '\n'; f.close(); std::cout << f.is_open() << '\n'; }
    { std::fstream f(name, std::ios::in | std::ios::out | std::ios::binary); f.seekp(5); f.write("ONE", 3); f.seekg(0); std::getline(f, line); std::cout << line << '\n'; f.seekg(0, std::ios::end); std::cout << f.tellg() << '\n'; std::ostringstream o2; f.seekg(0); o2 << f.rdbuf(); std::cout << o2.str().size() << '\n'; }
    { std::ofstream f(name, std::ios::binary | std::ios::trunc); int data[3] = {1, 2, 3}; f.write(reinterpret_cast<char*>(data), sizeof data); std::ofstream g = std::move(f); g.put('!'); }
    { std::ifstream f(name, std::ios::binary | std::ios::ate); std::cout << f.tellg(); f.seekg(4); int x; f.read(reinterpret_cast<char*>(&x), 4); std::cout << ' ' << x << '\n'; }
    std::remove(name); std::ifstream none(name); std::cout << !none << none.is_open() << '\n';

    char mem[8]; std::ospanstream sp(mem); sp << "ab" << 12; std::cout << std::string_view(sp.span()) << '\n'; std::ispanstream ip(std::span<const char>("7 8", 3)); ip >> a >> b; std::cout << a + b << '\n';
    std::osyncstream(std::cout) << "synced " << 1 << '\n'; std::wostringstream ws; ws << L"wide " << 12 << std::setw(4) << L'x'; std::cout << ws.str().size() << '\n'; std::stringstream both; both << 1 << ' ' << 2; both >> a >> b; std::cout << a + b << both.eof() << '\n'; std::cerr << ""; std::clog << "";
}
