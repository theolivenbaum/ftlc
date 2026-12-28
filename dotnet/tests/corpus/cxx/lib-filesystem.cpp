// <filesystem>: paths, and a small tree in a directory of its own.
#include <algorithm>
#include <chrono>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <vector>
#include <unistd.h>
namespace fs = std::filesystem;

int main() {
    for (fs::path p : {"/usr/lib/libx.so.1", "a/b/../c/./d.txt", "", "/", "dir/", ".hidden", "a//b", "../x.tar.gz", "."}) {
        std::cout << p << " root=" << p.root_path() << " rel=" << p.relative_path() << " parent=" << p.parent_path() << " name=" << p.filename() << " stem=" << p.stem() << " ext=" << p.extension() << " norm=" << p.lexically_normal() << ' ' << p.is_absolute() << p.has_extension() << " :";
        for (auto& e : p) std::cout << ' ' << e.string();
        std::cout << '\n';
    }
    fs::path p = "/home"; p /= "me"; p += "too"; p = p / "f.txt"; std::cout << p << ' ' << p.replace_extension("md") << ' ' << p.replace_filename("g") << ' ' << p.remove_filename() << '\n';
    std::cout << fs::path("/a/b/c").lexically_relative("/a/d") << fs::path("a") / "/b" << (fs::path("a/b") == "a//b") << (fs::path("a") < "b") << fs::path("x").compare("y") << fs::path("/a/b").lexically_proximate("/a") << '\n';

    fs::path root = fs::temp_directory_path() / ("ftlc-fs-" + std::to_string(getpid()));
    std::cout << fs::create_directories(root / "one/two") << fs::create_directory(root / "one") << fs::exists(root) << fs::is_directory(root / "one") << fs::is_empty(root / "one/two") << '\n';
    std::ofstream(root / "one/a.txt") << "hello"; std::ofstream(root / "one/two/b.bin") << std::string(1000, 'x'); std::ofstream(root / "z") << "";
    std::cout << fs::file_size(root / "one/a.txt") << fs::is_regular_file(root / "z") << fs::is_empty(root / "z") << '\n';
    fs::create_symlink("one/a.txt", root / "link"); std::cout << fs::is_symlink(root / "link") << fs::read_symlink(root / "link") << fs::file_size(root / "link") << fs::equivalent(root / "link", root / "one/a.txt") << fs::is_symlink(fs::symlink_status(root / "link")) << '\n';
    std::vector<std::string> names;
    for (const fs::directory_entry& e : fs::directory_iterator(root)) names.push_back(e.path().filename().string() + (e.is_directory() ? "/" : "") + (e.is_symlink() ? "@" : ""));
    std::ranges::sort(names); for (auto& n : names) std::cout << n << ' '; names.clear();
    for (auto it = fs::recursive_directory_iterator(root); it != fs::recursive_directory_iterator(); ++it) names.push_back(std::to_string(it.depth()) + fs::relative(it->path(), root).string());
    std::ranges::sort(names); for (auto& n : names) std::cout << n << ' '; std::cout << '\n';
    fs::copy_file(root / "one/a.txt", root / "copy"); std::cout << fs::copy_file(root / "one/a.txt", root / "copy", fs::copy_options::skip_existing) << fs::copy_file(root / "one/a.txt", root / "copy", fs::copy_options::overwrite_existing);
    fs::copy(root / "one", root / "three", fs::copy_options::recursive); std::cout << fs::exists(root / "three/two/b.bin") << fs::file_size(root / "three/two/b.bin") << '\n';
    fs::rename(root / "copy", root / "moved"); fs::resize_file(root / "moved", 2); std::cout << fs::exists(root / "copy") << fs::file_size(root / "moved") << fs::hard_link_count(root / "moved") << '\n'; fs::create_hard_link(root / "moved", root / "hard"); std::cout << fs::hard_link_count(root / "moved") << '\n';
    fs::permissions(root / "moved", fs::perms::owner_read | fs::perms::owner_write); fs::permissions(root / "moved", fs::perms::group_read, fs::perm_options::add); std::cout << std::oct << (int)fs::status(root / "moved").permissions() << std::dec << '\n';
    auto t = fs::last_write_time(root / "z"); fs::last_write_time(root / "z", t - std::chrono::hours(1)); std::cout << (t - fs::last_write_time(root / "z") == std::chrono::hours(1)) << '\n';
    std::error_code ec; std::cout << fs::file_size(root / "nope", ec) + 1 << (ec == std::errc::no_such_file_or_directory) << fs::remove(root / "nope") << fs::exists(root / "nope", ec) << !ec << '\n';
    try { fs::file_size(root / "nope"); } catch (const fs::filesystem_error& e) { std::cout << e.code().value() << (e.path1() == root / "nope") << e.path2().empty() << '\n'; }
    try { fs::create_directory(root / "x/y/z"); } catch (const std::system_error& e) { std::cout << e.code().message() << '\n'; }
    fs::path cwd = fs::current_path(); fs::current_path(root); std::cout << (fs::absolute("z") == root / "z") << (fs::canonical("one/../one/./two") == fs::canonical(root) / "one/two") << (fs::weakly_canonical("one/../q/r") == fs::canonical(root) / "q/r") << '\n'; fs::current_path(cwd);
    std::cout << (fs::space(root).capacity > 0) << (int)fs::status(root / "nope").type() << (fs::status(root).type() == fs::file_type::directory) << '\n';
    std::cout << fs::remove(root / "link") << fs::remove_all(root) << fs::exists(root) << '\n';
}
