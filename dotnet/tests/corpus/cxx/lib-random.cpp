// <random>: the engines give the numbers the standard fixes; distributions have the moments they should.
#include <array>
#include <cmath>
#include <iostream>
#include <random>
#include <sstream>
#include <vector>
template <class E> unsigned long long nth(int n) { E e; e.discard(n - 1); return e(); }
template <class D> bool moments(D d, double mean, double var) {
    std::mt19937_64 g(7); double s = 0, q = 0; const int n = 100000; for (int i = 0; i < n; i++) { double x = d(g); s += x; q += x * x; }
    s /= n; q = q / n - s * s; return std::abs(s - mean) < 0.03 * (1 + std::abs(mean)) && std::abs(q - var) < 0.06 * (1 + var);
}
int main() {
    std::cout << nth<std::minstd_rand0>(10000) << ' ' << nth<std::minstd_rand>(10000) << ' ' << nth<std::mt19937>(10000) << ' ' << nth<std::mt19937_64>(10000) << '\n';
    std::cout << nth<std::ranlux24_base>(10000) << ' ' << nth<std::ranlux48_base>(10000) << ' ' << nth<std::ranlux24>(10000) << ' ' << nth<std::ranlux48>(10000) << ' ' << nth<std::knuth_b>(10000) << '\n';
    std::mt19937 a(5), b(5); a.discard(10); for (int i = 0; i < 10; i++) b(); std::cout << (a == b) << (a() == b()) << std::mt19937::min() << ' ' << std::mt19937::max() << ' ' << std::mt19937::default_seed << '\n';
    std::stringstream ss; ss << a; std::mt19937 c; ss >> c; std::cout << (c == a) << (c() == a()) << '\n';
    std::seed_seq seq{1, 2, 3}; std::array<unsigned, 4> out; seq.generate(out.begin(), out.end()); for (unsigned x : out) std::cout << x << ' '; std::mt19937 s(seq); std::cout << s() << ' ' << seq.size() << '\n';
    std::independent_bits_engine<std::mt19937, 40, unsigned long long> ib; std::shuffle_order_engine<std::minstd_rand, 16> so; std::discard_block_engine<std::minstd_rand, 5, 2> db; std::cout << ib() << ' ' << so() << ' ' << db() << ' ' << (db.discard(3), db()) << '\n';
    std::mt19937 g(1); std::cout << std::generate_canonical<double, 53>(g) << '\n';
    std::uniform_int_distribution<int> die(1, 6); std::array<int, 7> seen{}; for (int i = 0; i < 6000; i++) seen[die(g)]++; bool even = seen[0] == 0; for (int i = 1; i <= 6; i++) even &= seen[i] > 850 && seen[i] < 1150; std::cout << even << die.a() << die.b() << die.min() << die.max() << '\n';
    std::cout << moments(std::uniform_int_distribution<>(0, 9), 4.5, 8.25) << moments(std::uniform_real_distribution<>(2, 4), 3, 1.0 / 3) << moments(std::bernoulli_distribution(0.3), 0.3, 0.21) << moments(std::binomial_distribution<>(20, 0.4), 8, 4.8) << moments(std::negative_binomial_distribution<>(3, 0.5), 3, 6) << moments(std::geometric_distribution<>(0.25), 3, 12) << moments(std::poisson_distribution<>(4), 4, 4) << moments(std::poisson_distribution<>(40), 40, 40)
              << moments(std::exponential_distribution<>(2), 0.5, 0.25) << moments(std::gamma_distribution<>(3, 2), 6, 12) << moments(std::weibull_distribution<>(2, 1), 0.886227, 0.214602) << moments(std::extreme_value_distribution<>(1, 0.5), 1.288608, 0.411234) << moments(std::normal_distribution<>(5, 2), 5, 4) << moments(std::lognormal_distribution<>(0, 0.25), 1.031743, 0.068654) << moments(std::chi_squared_distribution<>(4), 4, 8) << moments(std::student_t_distribution<>(10), 0, 1.25) << moments(std::fisher_f_distribution<>(5, 20), 10.0 / 9, 0.709) << moments(std::cauchy_distribution<>(0, 1e-9), 0, 0)
              << moments(std::discrete_distribution<>({1, 2, 1}), 1, 0.5) << '\n';
    std::vector<double> iv{0, 1, 3}, w{1, 1}; std::cout << moments(std::piecewise_constant_distribution<>(iv.begin(), iv.end(), w.begin()), 1.25, 0.770833) << moments(std::piecewise_linear_distribution<>({0.0, 2.0}, [](double x) { return x + 1e-9; }), 4.0 / 3, 2.0 / 9) << '\n';
    std::discrete_distribution<> dd{1, 3}; for (double x : dd.probabilities()) std::cout << x << ' '; std::normal_distribution<> n1(1, 2), n2(n1.param()); std::cout << (n1 == n2) << n1.mean() << n1.stddev() << '\n'; std::random_device rd; std::cout << (rd() != rd() || rd() != rd()) << '\n';
}
