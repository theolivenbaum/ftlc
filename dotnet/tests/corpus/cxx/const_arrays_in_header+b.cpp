#include "const_arrays_in_header.h"
volatile const int v = 8;
int other() { return tab[1] + ctab[0] + names[1][0] + ps[1].y + cp.x; }
