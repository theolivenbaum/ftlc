# Tcl: an interpreter; its own test suite, without files, processes and sockets
S=$SRC/tcl
build() { $S/unix/configure --disable-shared --disable-load CC="$CC" CFLAGS="$OPT" > conf.log 2>&1 || { tail -5 conf.log >&2; return 1; }; make -j $JOBS binaries > make.log 2>&1 || { grep -m3 "error" make.log >&2; return 1; }; cp tclsh main; }
check() {
  export TCL_LIBRARY=$S/library; cat > r.tcl <<'T'
set dir [lindex $argv 0]; package require tcltest; tcltest::configure -testdir $dir -tmpdir [pwd]/tmp -singleproc 0 -file {append.test apply.test assemble.test binary.test case.test clock.test compExpr.test compExpr-old.test compile.test concat.test coroutine.test dict.test encoding.test error.test eval.test execute.test expr.test expr-old.test for.test foreach.test format.test get.test history.test if.test incr.test info.test join.test lindex.test link.test linsert.test list.test llength.test lmap.test lrange.test lrepeat.test lreplace.test lsearch.test lset.test mathop.test misc.test namespace.test nre.test obj.test oo.test parse.test parseExpr.test proc.test reg.test regexp.test regexpComp.test scan.test set.test split.test string.test stringComp.test subst.test switch.test tailcall.test trace.test upvar.test uplevel.test utf.test util.test var.test while.test zlib.test}; tcltest::runAllTests
T
  mkdir -p tmp; ./main r.tcl $S/tests > t.log 2>&1 || true; grep "Total" t.log; grep "==== .* FAILED" t.log | sort -u || true
}
bench() { export TCL_LIBRARY=$S/library; time_of procs "echo 'proc f n {expr {\$n<2?\$n:[f [expr {\$n-1}]]+[f [expr {\$n-2}]]}}; puts [f 26]; set l {}; for {set i 0} {\$i<300000} {incr i} {lappend l [expr {\$i*7919%10007}]}; puts [llength [lsort -integer -unique \$l]]; set d {}; foreach x \$l {dict incr d \$x}; puts [dict size \$d]' > f.tcl; TCL_LIBRARY=$S/library ./main f.tcl"; }
