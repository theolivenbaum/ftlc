# Eigen: linear algebra with templates; products, decompositions and solvers
# language: c++
S=$SRC/eigen
build() {
  cat > m.cpp <<'C'
#include <Eigen/Dense>
#include <Eigen/Sparse>
#include <cstdio>
#include <cstdlib>
using namespace Eigen;
template <class T> static void run(const char* n, int k, int turns) {
  typedef Matrix<T, Dynamic, Dynamic> M; M a(k, k), b(k, k); unsigned s = 7; for (int i = 0; i < k; i++) for (int j = 0; j < k; j++) { s = s * 1103515245u + 12345; a(i, j) = T(int(s >> 16 & 1023) - 512) / 64; b(i, j) = T(int(s >> 8 & 255)) / 16 + (i == j ? k : 0); }
  double sum = 0; for (int t = 0; t < turns; t++) { M c = a * b; sum += double(c.trace()); M sp = b * b.transpose() + M::Identity(k, k); Matrix<T, Dynamic, 1> v = c.col(t % k), x = sp.llt().solve(v), y = b.partialPivLu().solve(v), z = b.householderQr().solve(v); sum += double((sp * x - v).norm() < 1e-1 * v.norm()) + double((y - z).norm() < 1e-2 * y.norm()); if (t == 0) { JacobiSVD<M> d(a.topLeftCorner(24, 24)); SelfAdjointEigenSolver<M> e(sp.topLeftCorner(30, 30)); std::printf("%s %.3e %.3e\n", n, double(d.singularValues()(0)), double(e.eigenvalues()(29))); } }
  std::printf("%s %.4e\n", n, sum); }
int main(int, char** v) { int t = atoi(v[1]); run<double>("double", 120, t); run<float>("float", 120, t); Matrix4f q = Matrix4f::Identity() * 2; q(0, 3) = 1; for (int i = 0; i < t * 20000; i++) q = (q * q.inverse() + q) * 0.5f; std::printf("%.4f\n", q.sum());
  typedef Triplet<double> T; std::vector<T> l; int n = 40 * 40; for (int i = 0; i < n; i++) { l.push_back(T(i, i, 4)); if (i % 40) l.push_back(T(i, i - 1, -1)), l.push_back(T(i - 1, i, -1)); if (i >= 40) l.push_back(T(i, i - 40, -1)), l.push_back(T(i - 40, i, -1)); } SparseMatrix<double> A(n, n); A.setFromTriplets(l.begin(), l.end()); SimplicialLDLT<SparseMatrix<double>> f(A); ConjugateGradient<SparseMatrix<double>> c(A); VectorXd o = VectorXd::Ones(n); std::printf("%.6f %d\n", f.solve(o).sum(), (int)((f.solve(o) - c.solve(o)).norm() < 1e-8)); }
C
  $CXX $OPT -std=c++14 -DEIGEN_DONT_VECTORIZE -I$S m.cpp -o main
}
check() { ./main 1; ./main 3; }
bench() { time_of solvers './main 40'; }
