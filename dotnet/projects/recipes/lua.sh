# Lua: an interpreter; its own test suite, small programs
# needs: lua lua-tests
build() { objects CC "-std=gnu99 -DLUA_COMPAT_5_3 -DLUA_USE_POSIX" $(ls $SRC/lua/src/*.c | grep -v luac.c); link CC main -lm; cp -r $SRC/lua-tests t; }
check() {
  (cd t; ../main -e "_U=true; math.randomseed(42)" all.lua) > suite.log 2>&1 || { tail -5 suite.log >&2; return 1; }
  grep "final OK" suite.log
  echo 'local t={} for i=1,1000 do t[i]=(i*7919)%1009 end table.sort(t) print(#t,t[1],t[500],string.format("%.14g %a",math.sin(1),1/3),("x"):rep(3,","),table.concat(t,",",1,20))' > p.lua; ./main p.lua
}
bench() {
  time_of calls "./main -e 'local function f(n) if n<2 then return n end return f(n-1)+f(n-2) end print(f(34))'"
  time_of mixed "./main -e 'local t={} for i=1,400000 do t[i]=(i*1103515245+12345)%2147483648 end table.sort(t) local s={} for i=1,200000 do s[#s+1]=tostring(t[i]%977) end local c={} for w in table.concat(s,\" \"):gmatch(\"%d+\") do c[w]=(c[w] or 0)+1 end local n=0 for k,v in pairs(c) do n=n+v*#k end print(n)'"
  time_of trees "./main -e 'local function t(d) if d==0 then return {} end return {t(d-1),t(d-1)} end local function c(t) return t[1] and 1+c(t[1])+c(t[2]) or 1 end local n=0 for i=1,10 do n=n+c(t(15)) end print(n)'"
  time_of matrix "./main -e 'local n=200 local function m(f) local r={} for i=1,n do r[i]={} for j=1,n do r[i][j]=f(i,j) end end return r end local a,b=m(function(i,j) return i+j/3 end),m(function(i,j) return i-j/7 end) local s=0.0 for i=1,n do local x=a[i] for j=1,n do for k=1,n do s=s+x[k]*b[k][j] end end end print(s)'"
}
