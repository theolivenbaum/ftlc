# Box2D: physics; its own tests, a pile of boxes to the last bit
# language: c++
S=$SRC/box2d
build() {
  F="-std=c++11 -I$S/include -I$S/src"; objects CXX "$F" $(find $S/src -name '*.cpp'); mv o lib; $CXX $OPT $F -DDOCTEST_CONFIG_NO_POSIX_SIGNALS $S/unit-test/*.cpp lib/*.o -o unit
  cat > m.cpp <<'C'
#include "box2d/box2d.h"
#include <cstdio>
#include <cstdlib>
int main(int, char** v) { b2World w(b2Vec2(0, -10)); b2BodyDef g; b2EdgeShape e; e.SetTwoSided(b2Vec2(-60, 0), b2Vec2(60, 0)); w.CreateBody(&g)->CreateFixture(&e, 0); b2Body* last = 0;
  for (int i = 0; i < 24; i++) for (int j = i; j < 24; j++) { b2BodyDef d; d.type = b2_dynamicBody; d.position.Set(-7 + 0.5625f * i + 1.125f * (j - i), 0.75f + 1.0f * i); last = w.CreateBody(&d); b2PolygonShape s; s.SetAsBox(0.5f, 0.5f); b2CircleShape c; c.m_radius = 0.45f; if ((i + j) % 5) last->CreateFixture(&s, 5); else last->CreateFixture(&c, 5); }
  for (int i = atoi(v[1]); i > 0; i--) w.Step(1.0f / 60, 8, 3); double x = 0, y = 0; for (b2Body* b = w.GetBodyList(); b; b = b->GetNext()) x += b->GetPosition().x, y += b->GetAngle(); std::printf("%d %.6f %.6f %a\n", w.GetContactCount(), x, y, last->GetPosition().y); }
C
  $CXX $OPT $F m.cpp lib/*.o -o main
}
check() { ./unit > t.log 2>&1 || { grep -m3 -A3 ERROR t.log >&2; return 1; }; sed 's/\x1b\[[0-9;]*m//g' t.log | grep "test cases\|assertions"; ./main 60; ./main 400; }
bench() { time_of pile './main 1200'; }
