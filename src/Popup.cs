// Finds the way out of the "Welcome back" window, which the game shows after a while away and which covers the numbers.
// It only tells what was earned. The window is known by its title and its cross, both exactly in their place; it is left
// with its own button "Continue watching". Other windows are not touched.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

static class Popup
{
    // Where the pieces are in a game window of 1112 wide. The window grows with what it has to tell, so only the heights change.
    const int Width = 1112, TitleX = 351, CrossX = 684, WatchX = 615, CrossAboveTitle = 7;
    static readonly Piece Title = new Piece(106, 18,
        "Ly8vLy8vLy8vLy8vLy8vLy8vLy8vLy8vLy4vLy8uLy4vLi8uLy4vLi8uLy4vLi4uLy4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi8uLy4vLi" +
        "8uLy4vLi8uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi0uLi4tLi0uLS4tLi0uLS4tLi0uLS4tLi0vLy8vLy8vLy8vLy8v" +
        "Ly8vLy8vLy8vLy8vLy8vLy8vLy8uLy8vLi8uLy4vLi8uLy4vLi8uLy4vLi8uLi4vLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uL17U4YQuLmzaqC4uOMjmmS4uLi" +
        "4uLi4uZcfZci4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLS6w3Z4uLi4tLi0uLS4tLi0uLS4tLi0uLS16z9BdLS0tLS0tLS8vt+evLy+a5s1LL3Db23AvLy8vLy4vL3Le" +
        "3nIvLi8uLy4vLi8uLy4vLi8uLy4uLi8uLi4uLi4uLi4uLi4uLi4uLi4uLi4uyeegLi4uLi4uLi4uLi4uLi4uLi4uLi4ujOPUXi4uLi4uLi4vLpHkzUovw+fffS6c5sQ4Li4uLi4uLi5y3t5yLi4uLi" +
        "4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLsnnny4uLi4uLi4tLi4uLS4tLi0uLS4tLozj1F4tLi0tLS4tLy9k1+B9bNrn56kvw+agLziY2ublwmIvct7eci84ltbm5sxxL3HM" +
        "5ebali4vydK34+XMltbm4KU4Li6F1eblzHYuLi4uLi7J597l5dCBLi6a5ufm2ZYuLjiW1ubmzHGM49Reetzhjy4uLi4uLrvnqJrm1uHNctrddC6j5efn5+fSXnLe3nIuo+Xn5+fmnG7a5+fn5+SULs" +
        "nn5+fn5+fn5+fhhi6O4efn5+fbdS4uLi0uyefn5+fn3Hktfd/n5+fbby2j5efn5+acjOPUddPloy0tLS0vLy+U5c3F5qPR4LDmy0tk1+GUOF3K5pxy3t5yZNfltE1iu3Cv59NuTbjmy0rJ58dZqObc" +
        "hGjV56BKy+WoQk2657EuLi4uLsnnpzhpyue7Li4uLmLS5ppj1+W0TGK6cIzj2dDlpTcuLi4uLy4vZtfm5dpsruff5qcuiuLn5+fn5+e3ct7ecori1WAuLi4uyeegLi594NReyeefLozj1F4ut+egb9" +
        "zn5+fn5+fJLi4uLi7J558uLpPlyS1xx+Xn5+efieLVYC0uLS6M4+fn5JQtLS0tLS8vLy+95+fDL4Th5+B9L43j5+fn5+fntXLe3nKN49ReLy4vLsnnoC4vfeDUX8nnoC+N49RfLrfnoHLe5+fn5+fn" +
        "xy4uLi4uyeegLi6U5clj1+fn5+fnoIzj1F4uLi4ujOPm0+XXaS4uLi4uLi4ulOXllC5KzefNSi5w3N6OQi4uLi5y3t5ybNrlrU1csXuv58xiV73nyDfJ558ujOPUXi63559a0+OfTC4uLi0uLi4tLs" +
        "nnpzdozOe3jOPadlbP559r2uWtTFyxe4zj1WfF57c3LS0tLy8vL2za12YvL6nnqS8vOLbm5+fn33suct7hhi+15ufn5+eodtvn5+fn4Y8vyeegLo3j1F4ut+egLqPl5+fn5JEuLi4uLi7J5+fn5+fb" +
        "dXvf5+fn5+e/N7Xm5+fn56iM49ReedzjkC4uLi8uLy4vw7suLi572IQuLi5Crd/n5+eoLkrF5bIuQqjf5+XMdi56z+Xm2pYuLsnnny6M49ReLrfnoC43ndvm5+e9Li4uLi4uydnX5uXMdi43nuDn27" +
        "ThzVZCp9/n5cx2jOPUXS2l5tJdLS0vLy8vLy8vLy8vLy8vLy8vLy8vLy8vLy8vLy8vLy4vLi8uLy4vLi8uLy4vLi8uLy4vLi4uLy4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4u" +
        "Li4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLS4uLi0uLS4tLi0uLS4tLi0uLS4tLi0uLS0tLi0tLS0tLS0tLS0tLS" +
        "0tLS0tLS0tLS8vLy8vLy8vLy8vLy8uLy4vLi8uLy4vLi8uLy4vLi8uLy4uLi8uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4u" +
        "Li0vLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4tLi4uLS4tLi0uLS4tLi0uLS4tLi0uLS4tLS0tLS0tLS0tLS0t");
    static readonly Piece Cross = new Piece(31, 31,
        "KyopKSdHY3R7e3t7e3t7e3t7e3t7e3t5blk6JygpKioqKT9vbF9VUVFRUVFRUVFRUVFRUVFRUVhkdFwoKSopKEV5XUxHRkZGRkZGRkZGRkZGRkZGRkZGSE9naiopKDd7WEdGRkVGRkZFRkZGRUZGRk" +
        "VGRkZFRkZGSmZjKCdlYEVERERERERERERERERERERERERERERERERJbkY4c0hERERERERERERERERERERERERERERERERERFlpUGFDQ0NDQ0NDQ0NDQ0NDQ0NDQ0NDQ0NDQ0NDQ0NGdl5WQ0NDQ0ND" +
        "Q0NDQ0NDQ0NDQ0NDQ0NDQ0NDQ0NDQ2pjUUJBQkFCQUJBQkFCQUJBQkFCQUJBQkFCQUJBQkFmYlBCQUFBQUFBQUJBQUFBQUFBQkFBQUFBQUFCQUFBZmJQQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQE" +
        "BAQGViUEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBmYk8/Pz8/Pz8/Pz8/l8NkPz+HyG8/Pz8/Pz8/Pz8/ZWJPPz4/Pj8+Pz4/PpPezGmN3c9vPz4/Pj8+Pz4/PmViTz4+Pj4+Pj4+Pj4+kt7T" +
        "3c9vPj4+Pj4+Pj4+Pj5lYk89PT09PT09PT09PT2h5dp5PT09PT09PT09PT09ZWJOPDw8PDw8PDw8PDyS3tPdz208PDw8PDw8PDw8PGViTjw8PDw8PDw8PDyS3sxni93PbTw8PDw8PDw8PDxlYk07Oz" +
        "s7Ozs7Ozs7lcJhOzuFx2w7Ozs7Ozs7Ozs7ZWJNOzo7Ojs6Ozo7Ojs6Ozo7Ojs6Ozo7Ojs6Ozo7OmViTDk5OTk5OTk5OTk5OTk5OTk5OTk5OTk5OTk5OTllYk06OTk5Ojk5OTo5OTk6OTk5Ojk5OTo5" +
        "OTk6OTk5ZWJMODg4ODg4ODg4ODg4ODg4ODg4ODg4ODg4ODg4OGVeUDg4ODg4ODg4ODg4ODg4ODg4ODg4ODg4ODg4ODhpT1w3Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3djZxNzY3Njc2NzY3Nj" +
        "c2NzY3Njc2NzY3Njc2NzY3TGgjZFM1NTU1NTU1NTU1NTU1NTU1NTU1NTU1NTU1NWtEJDR7RjU1NTU1NTU1NTU1NTU1NTU1NTU1NTU1NVthJCUiQnlMNDQ0NDQ0NDQ0NDQ0NDQ0NDQ0NDQ0NV1pJCUn" +
        "JSI6bWZNOzQ0NDM0NDQ0NDQ0MzQ0NDZBVnNaISImKCYkIh9EYnR7e3t7e3t7e3t7e3t7e3t5blc0HyEjKA==");
    static readonly Piece Watch = new Piece(100, 29,
        "KCcoJiZilrfGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbGxsbCrINIJSYnJygnJ1C0xNTa3d3d3d" +
        "3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d3d29jPwY4nJicnJlzE09TJxsfGx8bHxsfGx8bHxsfGx8bH" +
        "xsfGx8bHxsfGx8bHxsfGx8bHxsfGx8bHxsfGx8bHxsfGx8bHxsfGx8bHxsfGx8bHxsfGx8bHxsfGx8bHxsfGx8bHxsfGzdnJqiwlJkTG0sjExMTExMTExMTExMTExMTExMTExMTExMTExMTExMTExM" +
        "TExMTExMTExMTExMTExMTExMTExMTExMTExMTExMTExMTExMTExMTExMTExMTExMTExMTExMTExMTE0MucJCWfzcTEw8TDxMPDw8TDxMPEw8PDxMPEw8TDw8PEw8TDxMPDw8TDxMPEw8PDxMPEw8TD" +
        "w8PEw8TDxMPDw8TDxMPEw8PDxMPEw8TDw8PEw8TDxMPDw8TDxMPEw8PDxMPEw8TPwV5FvsvBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwc" +
        "HBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwc2kcrnAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDA" +
        "wMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDHv46xvr6+vb6+vr2+vr69vr6+vb6+vr2+vr69vr6+vb6+vr2+vr69vr6+vb6+vr2+vr69vr6+vb6+vr2+vr69vr6+vb6+vr2+vr69vr6+vb6+vr2+vr69vr" +
        "6+vb6+vr2+vr69vrKWqb28vby9vL28vby9vL28vby9vL28vby9vL28vby9vL28vby9vL28vby9vL28vby9vL28vby9vL28vby9vL28vby9vL28vby9vL28vby9vL28vby9vL28vby9vL28vby9vL2t" +
        "lqi6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6rJaoubm5ubm5ubm5ub" +
        "m5ubm5ubm5ubm5ubm5ubm5ubJGi7m5ubm5ubm5ubm5ubm5ubm5ubm5ubm5ubm5ubm5ubm5ubm5ubm5ubm5ubm5skaLubm5ubm5ubm5ubm5ubm5ubm5uayWp7e3t7e3t7e3t7e3t7e3t7e3t7e3t7e3" +
        "t7e3t7e0SpC3t7e3t7e3t7e3t7e3t7e3t7e3t7e3t7e3t7e3t7e3t7e3t7e3t7eJRrC3t7RKkLe3t7e3t7e3t7e3t7e3t7e3t7eslqa2tra2tra2tra2cB4eV7a2tra2tra2tra2cFe2u8bBtra2tr" +
        "a2tra2tra2tra2tra2tra2tra2tra2tra2tnBXtra2tra2kEqztra6xsC2tra2tra2tra2tra2tra2tra2rJamtLS0tLS0tLS0bzW2xsO0bx4eh61FHh5FnzUeM2ceh4YeHh6GrUWHrUWGpTMeM6W0" +
        "tKU8lqVWrYZFnzMeRZ81HjOlbx4eb44eHh6Hbx6Ghx4eHoe0Vh4eRa20tLS0tLS0tKyWprOzs7Ozs7OzrEh3ubOzlT+1pD6iSZO1NY13XMS+So6OSr54SKpJjrBJjlh3xXdYs7O5XFmLKZlakr7EtT" +
        "+ed1zEmz+1xcGOSr54SLJKjo5KvnhIjz+1XHe3s7Ozs7Ozs7OslqWxsbGxsbGxsa9JdLGxsYtJsas/l0mNsUmNdFuxr0mNjUmvjkmsSY2vSYhIHh4eSKqxsY81UW5QP62TKB4pm3RbsYtJsbGxjUmv" +
        "jkmsSY2NSa+OSZg/qVtasbGxsbGxsbGxrJalsK+wr7CvsK+1dUipsK+cP6aYP6dIjK5IjI5br65IjIxIroxIq0iMrkiPW3fEw8G1sK+0SUinNVu3WHezP5uOWrCcP6awr4xIroxIq0iMjEiujEi2dh" +
        "4poLCvsK+wr7CvsKyWpK2trq2tra6trbxaHh4yqXUeHo+ySIusSIubKSiPSIuLSKuLSLB1Hh4ei680HjKgra2ts3V1tluOrY4eM0hxmykomXUeHmuLSKyLSKlIi4tIrItInjQeHlitra6tra2ura2s" +
        "lqSsrKysrKysrKysvsHBwbS8wcG5sr+5sr+5t8HBvL+5ub+yub+yvMHBwbm0wcHBtKysrKy8vKy+uay5wcG/vLfBwbe8wcG8ub+yub+3v7m5v7K5v7FtuqFRpqysrKysrKysq5aiqqqqqqqqqqqqqq" +
        "qqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqSKR4eja+qqqqqqqqqqquWoqmpqampqampqampqampqampqampqamp" +
        "qampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqamptL+/wLapqampqampqamslp+npqemp6anpqemp6anpqemp6anpqemp6anpqemp6anpqemp6" +
        "anpqemp6anpqemp6anpqemp6anpqemp6anpqemp6anpqemp6anpqemp6anpqemp6anpqemp6anpqemp6anrI6fpaWmpaalpqWlpaalpqWmpaWlpqWmpaalpaWmpaalpqWlpaalpqWmpaWlpqWmpaal" +
        "paWmpaalpqWlpaalpqWmpaWlpqWmpaalpaWmpaalpqWlpaalpqWmpaWlpqWmpaalkbByqomjpKOko6SjpKOko6SjpKOko6SjpKOko6SjpKOko6SjpKOko6SjpKOko6SjpKOko6SjpKOko6SjpKOko6" +
        "SjpKOko6SjpKOko6SjpKOko6SjpKOko6SjpKOko6SjpKOko3i+Q7tvkaOioqKjoqKio6KioqOioqKjoqKio6KioqOioqKjoqKio6KioqOioqKjoqKio6KioqOioqKjoqKio6KioqOioqKjoqKio6Ki" +
        "oqOioqKjoqKio6KioqOioqKjoqKio4GYoyGdomuKoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoK" +
        "CgoKCgoKCgm31st10iQMaPa3aJlJqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampqampiRgm1uqpkf" +
        "JCFaw5Zra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2txqqcoISUiIEuxsZZ9bWtra2" +
        "tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2tra2trcoWjvYsfICI=");
    // "Your characters": left with "Enter Game". "New Character" and "Sign out" are close below it, so the words must be right.
    internal const int CharsX = 408, CharsCrossX = 679, EnterX = 529, CharsCrossAbove = 6;
    internal static readonly Piece Chars = new Piece(136, 20,
        "Ly8uLy4vLi8uLy4vLi8uLi4vLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4tLi4uLS4tLi0uLS4tLi0uLS0tLi0tLS4tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS" +
        "0tLS0tLS0tLS0tLS0tLS0tLS0tLS0sLS4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLS4uLi0uLS4tLi0uLS4tLi0tLS4tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0t" +
        "LS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0sLSwtLC0sLSwsLC0sLCwsLCwvLy8vLy8uLy8vLi8uLy4vLi8uLy4vLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLqLnjy4uLi4uLi" +
        "4uLi4uLS4uLi0uLS4tLi0uLS4tLi0uLS4tLi0uLS0tLi0tLS4tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLk7Q548uLi4uLoflui4uLi4uLi4uLi4uLi4uLi4uLS4tLi0uLS4tLi0u" +
        "LS0tLi0tLS0tLS0tLS2i544tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0sLSwtLC0sLSwsLCwsLCwsLCwsLCwsLCwsLC4vl+jKSy4vLkvK4HkvLi4uLi" +
        "4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uoueOLi4uLS4tLi0uLS4tLi0uLS0tLi0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS1VwMUtLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0s" +
        "LS0tLC0uLk3Q548uLi6T6LouLi4uLi4uLi4uLi4uLi4uLi4uLi4uLS4uLi0uLS4tLi0uLS4tLi0tLS0tLaLnji0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tXtfMLS" +
        "0tLSwtLS0sLSwtLC0sLSwsLC0sLCwsLCwsLCwsLy8ulOjPSy9O0OB6Li8uLi4vLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi6i544uLi4uLi4uLS4tLi0uLS4tLi0uLS4tLi0u" +
        "LS4tLS0uLS0tLi0tLS0tLS0tLV7YzC0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0sLS4uLkrP6JcunOm6Li5YtOHr6+G0TS4uc+K6LS4uLqLnji4tuuKO0OvMLi0tLS4tLVe04evr344toueRqu" +
        "Ps5rdMLS03l9np7OOnNy0tcuK6p+TnjjeX2ens46c3LS0tQqfe6+zjpLrs7Ozs7KEtLHLK6ezjtEwsLKHnl8Xp115dweTs6dBkLCwuLy4vk+jQa9jfcS5k1evNqavW68lOLnPiui4uLi6i548uLrrm" +
        "2J04Li4uLi4uLmTX682pqMydLqLn0turq93rrC4tj+fWq6vd6aMtLXPi2stiLS2O59arq93poy0tTMnr1qumxbKFq9/YpqZ1LXvg47WmyuvFNy2i59qvQi1X0+a3przaciwtLi4uLkrP6MnrtC4uuu" +
        "mmLi4uOLnpni5z4rouLi4uoueOLi267LQtLi0uLS4tLjfF6aYtLS0tLS2i7NdkLS1/49RVLYimNy0tgeTONy1y4t9wLS0tiKY3LS2B5M43LbLquTctLS0tLV7XzC0tLUrK4XstLDe65YUtoezHNiws" +
        "i+e7LCwsTEEsLC8vLi8ulOjs33EuaNvVWC4uLy524couc+K6Li4uLqLnjy4uuueQLi4uLi4uLi514cc4Li4uLi4uouylLi4uStHYXy0uLS4tLl7Y2F8tc+LONy4tLi0uLS0tX9jYXl/Y1VctLS0tLS" +
        "1e2MwtLS1+48AtLS0tkOeiLaLspS0tLXzj12gtLS0tLC0uLi4uLkrP67IuLnPiwS4uLi4uX9jXW3Piui0uLS6i544uLbrjdy0tLS0tLS0tjuerLS0tLS0tLaLnkC0tLS3M4nItLXm3z+Hn7NheLXLi" +
        "uy0tLS0tebfP4efs2F5y4sAtLS0tLS0sXtfMLC0sjufs7Ozs7OzsuSyh548sLCw2s+npzIY2LCwsLi8uLi4vuuePLi5z4sEuLi4uLl/Y11xz4rouLi4uouePLi664nMuLi4uLi4uLo7npS4uLi4uLS" +
        "6i544uLS4tzOJzN7fr48yzqd3YXi1y4rotLS03t+vjzLOp3dhecuK7LS0tLS0tLV7YzC0tLY7nxKampqampoUtoueOLS0tLC1pv+TryEwsLC4uLi4uLrrnjy4uZ9vVVy4uLi514cYuc+LKLi4uLrrn" +
        "ji4tuuJzLS4tLi0tLS6F5cYtLS0tLS0toueOLS0tLczicnXhy00tLWDZ2F4tcuK6LS0tdeHLTC0tYNnYXmze1FQtLS0tLS1e18wsLSyF5cAsLSwtLC0sLKHnjiwsLCwsLCxWwOuiLCwuLy4vLi+654" +
        "8vLi6+6aYuLi44uemcLmjb22ouLmrb548uLrricy4uLi4uLi4uTdDmkS4uLi4uLqLnji4uLi3M4nOL57suLS6X6NhfLXPiui0uLYvnuy0tLZfo2F43wOmmLS0tLS0tXtjXWy0tV9Xhey0tLS0tLS2i" +
        "544tLS1GRi0tLJDnsSwtLi4uLi4uuueOLi4uZNfrzair1uq5OC0ut+vbq6/e0+eOLi264nMtLS0tLS0tLS174OnGp6vPnS2i544tLS0tzOJyZNvnvabA3+HYXi1y4rotLS1k2+e9psDf4dheLWTX68" +
        "2oqMiyLDfL6bu0li2Q5ua8pqjFz14soeeOLCwsjt+8pqrb438sLC4vLi4uL7rnjy4uLi5evOTs69qfOC4uLk645uzkqKPnjy4uuuJzLi4uLi4uLi4uLnjK5+zp034uoueOLi0uLczicy2C2Ovr04jY" +
        "2F4tcuK6LS0tLYLY6+vTiNjYXi0tYsLk7OnZkS0tdtjr55ctLYbU6ezp2Z83LaLnji0sLXLS6ezp0H4tLCwuLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi0uLi4tLi0uLS4tLi0uLS4tLS0tLS0tLS" +
        "0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0sLS0tLC0sLSwtLC0sLCwtLCwsLCwsLCwsLCwsLCwsLCwsLi8uLy4vLi4uLy4uLi4uLi4uLi4uLi4uLi4u" +
        "Li4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi0uLS4tLi0uLS4tLi0uLS4tLi0uLS4tLi0tLS4tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLC0sLSwtLC0sLS4uLi" +
        "4uLi4uLi4uLi4uLS4uLi0uLS4tLi0uLS4tLi0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0sLSwtLC0sLSwtLC0sLCwsLCwsLCws" +
        "LCwsLCwsLCwsLCwsLCwsLCwsLCw=");
    internal static readonly Piece CharsCross = new Piece(29, 30,
        "KysuS2FSSEVFRUVFRUVFRUVFRUVFRUhSYUouKisqN1pKMi0sLCwsLCwsLCwsLCwsLCwsLC0yS1o2KjReQCwrKysrKysrKysrKysrKysrKysrKyssQF4zVEQsKysrKysrKysrKysrKysrKysrKysrKy" +
        "ssRFRWLCsrKysrKysrKysrKysrKysrKysrKysrKyssVkIrKysrKysrKysrKysrKysrKysrKysrKysrKytCMysrKysrKysrKysrKysrKysrKysrKysrKysrKzMrKysrKysrKysrKysrKysrKysrKysr" +
        "KysrKysrKysrKysrKysrK0hQKysrKysrK01HKysrKysrKysrKysrKysrKytVyNRyKysrKytu1MdVKysrKysrKysrKysrKysrKzib5tpzKyssdNjmnDorKysrKysrKysrKysrKysrKzaY5tp3LHjZ5p" +
        "Y0KysrKysrKysrKysrKysrKysrKzaU5Nyk3OOVNCsrKysrKysrKysrKysrKysrKysrKzKR5OzjkDIrKysrKysrKysrKysrKysrKysrKysrLHPY7NhyKysrKysrKysrKysrKysrKysrKysrKyx12ObG" +
        "5tp2KysrKysrKysrKysrKysrKysrKyssetnllkCU5Nt4LSsrKysrKysrKysrKysrKysrLnvc45E0KzOR5Nx8LSsrKysrKysrKysrKysrKytWzuOQMisrKzKO5M1ZKysrKysrKysrKysrKysrKy5ueT" +
        "IrKysrKzB4by0rKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKyssKysrKysrKysrKysrKysrKysrKysrKysrKysrLDMrKysrKysr" +
        "KysrKysrKysrKysrKysrKysrKyszQisrKysrKysrKysrKysrKysrKysrKysrKysrK0JXKysrKysrKysrKysrKysrKysrKysrKysrKysrV1FFKysrKysrKysrKysrKysrKysrKysrKysrK0VRMFtCKy" +
        "srKysrKysrKysrKysrKysrKysrKytCWzArNFhONCsrKysrKysrKysrKysrKysrKys0Tlg0KioqKkZdVkxISEhISEhISEhISEhISEhMVl1FKikp");
    internal static readonly Piece Enter = new Piece(56, 17,
        "wcLBwsHCwcLBwsHCwcLBwsHCwcLBwsHCwcLBwsHCwcLBwsHCwcLBwsHCwcLBwsHCwcLBwsHCwcLAwcDAwMHAwMDBwMDAwcDAwMHAwMDBwMDAwcDAwMHAwMDBwMDAwcDAwMHAwMDBwMDAwcDAwMHAwL" +
        "6+vr6+vr6+vr6+vr6+vr6+vr6+vr6+vr6+vr6+vr6+vr6+vr6+vr6+vr6+vr6+vr6+vr6+vr6+vb29vb29vb29vb29vb29vb29vb29vb29vb29vb29vb29vb29vb29vb29vb29vb29vb29vb29vb27" +
        "u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7u7q6tU8jIyiXurq6urqTQbK6urq6urq6urq6urq6tk4jI0Gyurq6urq6urq6urq6urq6urq6urq6uL" +
        "izToC4uLh6IyMokE4jKJWuOCMvppEyLk+4uLNOT7i4uLh6IyOAs04jIyMjI4C4eiMjari4uLi3t7JOIyOAt3pOt2FOkECvt2Fpt3pOkC+lt7e3oDSUt7e3t7e3ek6yTmmgOqV6TqA6pa0+lLe3t7W1" +
        "sE1+tbW1eU61eU6PP62wTSMjIz+HP621tbWeM5KwTSN+YCMjTrBNfp46o48/hyMjIyN+tbW1s7SvTX20s7R4TbN4TZ5KrLNgZ7SztI4/rLSztK9NTbSvTWk6onhNsE1+nTqijz+WOqOztLO0s7Sysq" +
        "1NIyMokHdNsXdNqDcjfKg3Iy6hjT6qsrGysqg3IyMoi00jTDmcTXybOaGNPqp3IyNmsrKxsrCxsLGwsbCxsLGwsbCxsLGwsbCxsLGwsbCxsLGwsbCxsLGwsbCxsLGwsbCxsLGwsbCxsLGwsbCxrq+u" +
        "rq6urq6ur66urq6urq6vrq6urq6urq+urq6urq6ur66urq6urq6vrq6urq6urq+urq6urq6trq2tra6trq2ura2trq2ura6tra2ura6trq2tra6trq2ura2trq2ura6tra2ura6trq2tra6trqusq6" +
        "yrrKusq6yrrKusq6yrrKusq6yrrKusq6yrrKusq6yrrKusq6yrrKusq6yrrKusq6yrrKusqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqoqKio" +
        "qKioqKioqKioqKioqKioqKioqKioqKioqKioqKioqKioqKioqKioqKioqKioqKioqKioqA==");
    internal const double Alike = 0.95;               // the same piece in another picture is above 0.99, anything else far below

    // The middle of what closes "Welcome back", or Point.Empty.
    public static Point Find(Bitmap picture, double zoom) { return Look(picture, zoom, false); }
    // Is that window there at all, with whatever button?
    public static bool Shown(Bitmap picture, double zoom) { return Look(picture, zoom, false, true) != Point.Empty; }
    // The middle of "Enter Game", or Point.Empty.
    public static Point FindEnter(Bitmap picture, double zoom) { return Look(picture, zoom, true); }

    static Point Look(Bitmap picture, double zoom, bool characters, bool any = false)
    {
        if (Math.Abs(zoom - 1) > 0.01 || Math.Abs(picture.Width - Width) > 2 || picture.Height < 700) return Point.Empty;
        var part = new Rectangle(340, 0, 392, picture.Height); // the window is never wider
        var p = new byte[part.Width * part.Height * 4];
        BitmapData data = picture.LockBits(part, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try { for (int y = 0; y < part.Height; y++) Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), p, y * part.Width * 4, part.Width * 4); }
        finally { picture.UnlockBits(data); }

        if (characters)
        {
            for (int y = 40; y < part.Height - 100; y++)
            {
                if (Chars.At(p, part, CharsX, y) <= Alike || !Beside(CharsCross, p, part, CharsCrossX, y - CharsCrossAbove)) continue;
                for (int e = y + 60; e + Enter.H + 10 < part.Height; e++)
                    if (Enter.At(p, part, EnterX, e) > Alike && Gold(p, part, 420, e) && Gold(p, part, 690, e)) return new Point(EnterX + Enter.W / 2, e + Enter.H / 2);
                return Point.Empty;
            }
            return Point.Empty;
        }

        int title = 0;
        for (int y = 40; y < part.Height / 2 && title == 0; y++)
            if (Title.At(p, part, TitleX, y) > Alike && Beside(Cross, p, part, CrossX, y - CrossAboveTitle, 0.75)) title = y; // the cross looks different when it has the focus
        if (title == 0) return Point.Empty;
        for (int y = title + 100; y + Watch.H < part.Height; y++)
            if (Watch.At(p, part, WatchX, y) > Alike) return new Point(WatchX + Watch.W / 2, y + Watch.H / 2);
        // Another button means that the hunt has ended: that is for the user to read.
        return any ? new Point(CrossX + Cross.W / 2, title - CrossAboveTitle + Cross.H / 2) : Point.Empty;
    }

    // "Welcome back. While you were away for 17 min, you trained:" is a narrower window, with the button "Continue". It only tells what was
    // trained in town. Known by its title, its cross, the word "trained:" (which moves with the time before it) and that button.
    const int SmallCrossX = 642;
    static readonly Piece Go = new Piece(50, 16,
        "RENDQ0RDQ0NEQ0NDRENDQ0RDQ0NEQ0NDRENDQ0RDQ0NEQ0NDRENDQ0RDQ0NEQ0NDRENCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQk" +
        "JCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQEFBQUFBQUFAQUFBQUFBQUBBQUFBQUFB" +
        "QMzMQUFBQUFAQUFBQUFBQUBBQUFBQUFBQEBAQEBAa9bn59ZrQEBAQEBAQEBAQEC7zEBAzMxAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQD8/P0DM1mtAPz8/QD8/P0A/Pz9AP8zMQD8/P0A/Pz9APz8/QD" +
        "8/P0A/Pz9APz8/QD8+Pj4+ld6VPj4+atXn57s+u+fn57um5+fevefMfN7n5958pt58fN6matXn57s+Pj4+Pj4+Pj6m3nw+Pj671WqV3pW71WqV3pXMzD4+zMx83qY+zMym3nx83qbMzD582pU+Pj4+" +
        "PT09PZTelD09PcvLPWnVpbvVaZTelMvLPT3Ly3vepT3Ly6Xee3vettXn5+fnpT09PT09PD09adXLPT08u9VplN6Uu9VplN6Uy8s9PMvLe96lPcvLpd57e96ly8s9PT08PT09PDw7PDs8et7n596W1e" +
        "fnuju61WiT3pOl5+ely8t63qU7y8to1efn56V63ufnujs8Ozw7Ozs7Ozs7Ozs7Ozs7Ozs7Ozs7Ozs7Ozs7Ozs7Ozs7Ozs7Ozs7Ozs7Ozs7Ozs7Ozs7Ozs6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6" +
        "Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6Ojo6OTk5OTk5OTk5OTk5OTk5OTk5OTk5OTk5OTk5OTk5OTk5OTk5OT" +
        "k5OTk5OTk5OTk5OTk=");
    static readonly Piece Trained = new Piece(40, 14,
        "KioqKioqKioqKioqKioqKSoqKikqKSopKikqKSkpKSkpKSkpKSkpKSsqKyoqKisqKioqKioqKioqKioqKioqKioqKioqKioqKioqKioqKioqKioqKioqKSopKikqKSopKikqKSkpKSkpKSkpKSkpKS" +
        "kpKSkpKSkpKioqKioqKioqKioqKioqKm/ZiyoqKioqKioqKioqKikqyJ4pKioqKSoqKorOWyoqKioqKSopKikqKSopKikqKSkpKSkpKSkpKcidKSkpKSkqKlvT5+eets7TyMjn57Zb09N/yNPn3m9b" +
        "0+fjiyqe5+fnnrbebyoqKioqis5bKrXjiiopKorZb4rOf9OdKcidyJ0pis6O2YopyJ0pKSkpKSoqKovOWyq2yCoqtufn3m+Lzn/Oiyq2w9Pn5+feucgpKsieKSoqKikqKiqKzlsqtcgqi85bnd5vis" +
        "5/zooptbXInSkpKYrZbynInSkpKSkpKioqW9PnyLbIKlvT587TnovOf86LKra2b97n554qtufn55623m8qKioqKikqKSopKikqKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkqKioqKioqKioq" +
        "KioqKioqKioqKioqKikqKiopKioqKSopKikqKSopKioqKioqKikqKSopKikqKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSoqKioqKioqKioqKioqKioqKioqKioqKioqKioqKioqKioqKioqKik=");

    // The middle of its "Continue", or Point.Empty.
    public static Point FindTrained(Bitmap picture, double zoom)
    {
        Point title = Seek(Title, picture, zoom, new Rectangle(394, 60, 8, 400), Alike); if (title.IsEmpty) return Point.Empty;
        int top = title.Y - Title.H / 2;
        if (Seek(Cross, picture, zoom, new Rectangle(SmallCrossX - 2, top - CrossAboveTitle - 3, 5, 7), 0.75).IsEmpty) return Point.Empty;
        if (Seek(Trained, picture, zoom, new Rectangle(480, top + 90, 170, 60), 0.8).IsEmpty) return Point.Empty;
        return Seek(Go, picture, zoom, new Rectangle(505, top + 140, 11, 260), 0.93);
    }

    // The word on the game's button "Character", below the map. Its place is the same in town and in a hunt.
    static readonly Piece CharacterWord = new Piece(42, 13,
        "PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8PDw8Ozs7Ozs7Ozs7Ozs7Ozs7Ozs7Ozs7Ozs7Ozs7Oz" +
        "s7Ozs7Ozs7Ozs7Ozs7Ozs7V7Xc2azQejs7Ozs7Ozs7Ozs7Ozs7Ozs7RH9hOzs7Ozs7Ozs7Ozs7Ojo6s9V3eJHVi3JDVndyQ2dwd3V3ckM6VndthNePVlZ3Z01ycnI6Ojo6OTo60586Onne09y4isfX" +
        "uLrhxq7H17h92c/JvuLJotTO273e1aw6Ojk6OTk50ZM5OXnVeaTLh83iy7q7OYfN4sukzEI5edV5pN/J1NXWfDk5OTk5OTk5xr9CWIvVeKTLyaWZyLq6Ocmlmcikz1M5eNV4pNB6eJnVeDk5OTk5OD" +
        "g4f9nh4bzVeKPLt+Hg2Me5OLfh4NiQ0uHbmtDhtNLh26jVeDg4ODg4ODg4ODg4ODg4ODg4ODg4ODg4ODg4ODg4ODg4ODg4ODg4ODg4ODg4ODg4Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3" +
        "Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3Nzc3NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2");

    // The middle of that button, or Point.Empty.
    public static Point FindCharacter(Bitmap picture, double zoom)
    {
        return Seek(CharacterWord, picture, zoom, new Rectangle(448, 755, 14, 20), 0.93);
    }

    // The middle of the cross that closes the Character window. Only asked for when that window is surely open.
    public static Point FindCross(Bitmap picture, double zoom)
    {
        return Seek(Cross, picture, zoom, new Rectangle(620, 35, 200, 330), 0.75);
    }

    // Where a piece is, with its left top corner somewhere in "where": the best place, when that is good enough.
    internal static Point Seek(Piece piece, Bitmap picture, double zoom, Rectangle where, double enough)
    {
        if (Math.Abs(zoom - 1) > 0.01 || Math.Abs(picture.Width - Width) > 2 || picture.Height < 700) return Point.Empty;
        var part = Rectangle.Intersect(new Rectangle(where.X, 0, where.Width + piece.W, picture.Height), new Rectangle(0, 0, picture.Width, picture.Height));
        var p = new byte[part.Width * part.Height * 4];
        BitmapData data = picture.LockBits(part, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try { for (int y = 0; y < part.Height; y++) Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), p, y * part.Width * 4, part.Width * 4); }
        finally { picture.UnlockBits(data); }
        double best = enough; Point at = Point.Empty;
        for (int y = where.Y; y < where.Bottom; y++)
            for (int x = where.X; x + piece.W <= part.Right && x < where.Right; x++)
            {
                double like = piece.At(p, part, x, y);
                if (like > best) { best = like; at = new Point(x + piece.W / 2, y + piece.H / 2); }
            }
        return at;
    }

    // Chrome rounds heights, so the cross can be a pixel higher or lower beside the title.
    internal static bool Beside(Piece cross, byte[] p, Rectangle part, int x, int y, double alike = Alike) { return cross.At(p, part, x, y) > alike || cross.At(p, part, x, y + 1) > alike || cross.At(p, part, x, y - 1) > alike; }

    // The wide yellow button reaches to both sides of its words.
    internal static bool Gold(byte[] p, Rectangle part, int x, int top)
    {
        int i = ((top + 8) * part.Width + x - part.X) * 4;
        return p[i + 2] > 200 && p[i + 1] > 160 && p[i] > 80 && p[i] < 170;
    }

    // A small piece of the picture, compared by its shape: how bright it is all over does not matter.
    internal class Piece
    {
        public readonly int W, H;
        readonly double[] own; readonly double size;

        public Piece(int w, int h, string light)
        {
            W = w; H = h; byte[] b = Convert.FromBase64String(light); own = new double[b.Length];
            double mean = 0; foreach (byte v in b) mean += v; mean /= b.Length;
            for (int i = 0; i < b.Length; i++) { own[i] = b[i] - mean; size += own[i] * own[i]; }
        }

        // From 1 (the same) down to 0 (nothing alike).
        public double At(byte[] p, Rectangle part, int left, int top)
        {
            if (top < 0 || top + H > part.Height) return 0;
            double sum = 0, square = 0, both = 0; int n = W * H;
            for (int y = 0; y < H; y++)
            {
                int i = ((top + y) * part.Width + left - part.X) * 4;
                for (int x = 0; x < W; x++, i += 4) { double v = (p[i] + p[i + 1] + p[i + 2]) / 3.0; sum += v; square += v * v; both += v * own[y * W + x]; }
            }
            double spread = square - sum * sum / n;
            return spread < n ? 0 : both / Math.Sqrt(spread * size); // a plain area has no shape
        }
    }
}
