// The game's login page. Some accounts are asked for their password at every start. Chrome fills it in from its own saved
// passwords; the dashboard never sees, keeps or types it. It only finds the "Log in" button, and only when both fields are filled.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

static class LoginPage
{
    const int Width = 1112, Left = 790, Wide = 240;
    // Three pieces that are only together on this page: the label, the tick box line and the words on the button.
    static readonly Popup.Piece Label = new Popup.Piece(52, 14,
        "JSYlJiUmJSYlJiUmJSYlJiUmJSYlJiUmJSYlJiUmJSYlJiUmJSYlJiUmJSYlJiUmJSYlJiUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJiUmJSYlJi" +
        "UmJSYlJiUmJSYlJiUmJSYlJiUmJSYlJiUmJSYlJiUmJSYlJiUmJSYlJiUmJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJZN9JSUlJSUlJSUlJSUlJSUmfcTEu1ElJSYlJSUmJSUl" +
        "JiUlJSYlJSUmJSUlJiUlJSYlJSWUfSUlJiUlJSYlJSUmJSUlJX2TJX2mfcTEk1G7xJOTxLtkplFqjSWTfZPExH1AprG7ZLHExH0lJSUlJSUlJSUlJSUlJSZ9lCV9kyYla6x6oCYloGomJZR9lLFSpn" +
        "KxUlKxZbF9JpSUJZR9JiUmJSYlJiUmJSYlJiUlfcTEu1FqwMSxQH3EfUCxsUBqppqamqBqoCVApmSmUSWgaiWTfSUlJSUlJSUlJSUlJSUlJX2UJSVArGp9sUAlUqZAJZR9QLGUUbt9UqZAUbFlplEl" +
        "k5QllH0lJSUlJSUlJSUlJSUlJSV9kyUlJZPErKuSwMSTpsS7USWFUSWaUSWTxMR9QKZRJVG7xMR9JSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJS" +
        "UlJSUlJSUlJSUlJSQlJSUkJSUlJCUlJSQlJSUkJSUlJCUlJSQlJSUkJSUlJCUlJSQlJSUkJSUlJCUlJSQlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUlJSUl" +
        "JSUlJSUlJSQlJSUlJSUlJCUlJSUlJSUkJSUlJSUlJSQlJSUlJSUlJCUlJSUlJSUkJSUlJSU=");
    static readonly Popup.Piece Remember = new Popup.Piece(64, 14,
        "JSQlJCUkJSQlJCUkJSQlJCUkJSQlJCUkJSQlJCUkJSQlJCUkJSQlJCUkJSQlJCUkJSQlJCUkJSQlJCUkJSQlJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJC" +
        "QkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCST" +
        "fCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCUkk8TEsT8kJSQkJCUkJCQlJCQkJSQkJCUkJCQlJCQkk3wkJCUkJCQlJCQkJSQkJCUkJCQlJCQkJSQkJCUkJCQkJJN8JJN8ULvEpiSMmsSrsc" +
        "STJJPEwGpQoLHAmsS7UJPExLE/ULvEpiSTpsR8JCR8msCxq8SmJHzExHwkJCQkJCSTfCSmfaBqJJN8k6Y/q2pqq3mgJFGmZLZqfKYkpnyTfCSmk6BqJJN8k6YkJCQkfbE/pn1QsXGmPz+mUSQkJCQk" +
        "k8TEpj+xxMTEk5N8P6tqUKaJxMTEu3GmP3ymJJN8k3wkfJuxxMTEk5N8JCQkJHyTJKZ8P6aDwMTEwGokJCQkJJN8aqs/oGokJCSTfD+ralCmeaAkJCRRpj98piSTfJN8JJOToGokJCSTfCQkJCR9ky" +
        "SmfT+mcaY/JCQkJCQkJCOTfCR8u3C7xLE+k3w/q2pQpj6TxMR8UKY/fKYjk3yTxMSxP1C7xLE+k3wkIyQjfJMkpnw+plB8xMSTJCMkIyQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQk" +
        "JCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkIyQkJCMkJCQjJCQkIyQkJCMkJCQjJCQkIyQkJCMkJCQjJCQkIyQkJCMkJCQjJCQkIyQkJCMkJCQjJCQkIyQkJCQkJCQkJCQkJCQkJCQkJCQkJC" +
        "QkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQkJCQjIyMkIyMjJCMjIyQjIyMkIyMjJCMjIyQjIyMkIyMjJCMjIyQjIyMkIyMjJCMjIyQjIyMkIyMjJCMjIyQjIyM=");
    static readonly Popup.Piece Words = new Popup.Piece(42, 18,
        "vLu8vLy7vLu8u7y8vLu8u7y7vLy8u7y7vLu8vLy7vLu8u7y8vLu8u7y7urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urm6ubq5urm6ubq5urm6ubq5urm6ubq5urm6ub" +
        "q5urm6ubq5urm6ubq5uLi4uLm4uLi4uLi4ubi4uLi4uLi5uLi4uLi4uLm4uLi4uLi4ubi4uLi4uLe4t4gZiLe4t7i3uLe4t7i3uLe4t7i3uLe4qCxuuLe4t7i3uLe4t7i3tra2tocZh7a2tra2tra2" +
        "tra2tra2tra2tra2pixttra2tra2tra2tra2trW2tYcZh7W2tba1trW2tba1trW2tba1trW2tba1trW2tba1trW2tba1tLS0tIYZhrS0tLSlLBkZUrStQBkZGVK0tLSlLBlsrUA1GRkspbS0tLS0tL" +
        "S0tIUZhbS0tKUsUrSVIGxSLKWVIGy0tLS0lSBsrEBArKUsUrS0tLS0srKysoQZhLKysoQZhLKrP1JSLKOUIGuysrKykyBrqz9Ssqs/P6uysrKysrGxsYQZhLGysYQZhLGqP1KiKxkZP6qxsrGxkyBr" +
        "qj9Ssao/P6qxsbKxsLCwsIMZgrCwsKErUbCSH2qCH5KwsLCwsLCwkh9qqT5RsKk+P6mwsLCwsLCwsIIZGRkZH5KSHxkZabCCGRkZGWmwsLCwkh9pqT5RsKk+PqiwsLCwrq6urq6urq6urq6urq6urq" +
        "6QWK6uUD6nrq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq6urq55HxkZH5Curq6urq6urq6urq6urq6urq6uraysrK2srKytrKysraysrK2srKytrKysraysrK2srKytrKysraysrK2srKys" +
        "rKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysq6qqqquqqqqrqqqqq6qqqquqqqqrqqqqq6qqqquqqqqrqqqqq6qqqquq");
    static readonly Popup.Piece GoogleWords = new Popup.Piece(60, 20,
        "//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////" +
        "/////////////////////////////////////////////////////////////////////////////////////////////////hs5+UmMP2////////////////////////////////////////////" +
        "////////////////////////+baUlJSUlJSa6v//////////////////////////////////////////////////////////////////tJSUl7bEq5Sz/P/////////////3mC0fH2b1//////////" +
        "//////////////0kjp///////////////hl5Su9v///9/9//////////////t4OMD4////////////////////////////0kjp//////////////+yoaj5/////////////////////8Muz///////" +
        "3lAfLa3+6mofI5T79XYfSk+W0kjp+4ghJ6P+//////+dlLv///+ui4uLi4vh/////////5ZU9P/////yT5L7sy3KbHL3zC6yqD/e30CW0kjpsnP341Db//////+YlMD///+TZWVlZWXR/////////5" +
        "ZW9Ok5HznBONL/8E2YObv/+2h/cnL//3KW0kjpci44ODjD//////+klK7////IsrKSZWXa/////////7I03v//uznBONL/9FSYObv//m5/cnL//3KW0kjpcpv///////////+9lnbQ//////2GZWn3" +
        "//////////JaVdzvoznYRZL7szjSYnL3zDTCj0Df3j2W0kjpoE/m///////////vf3Z3wv//9rJlZaX////////////zgSMfMor31UIfMb//5lUfJ6P+8mEgVVSW0kjp9XYfH2b1////////1Xl2dn" +
        "Z2dnaRhPH/////////////////////////////////////////3UfH/////////////////////+SUdnZ2dnaV9P//////////////////////////////////////8m4fLaP+////////////////" +
        "////////4cm7vt3///////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////" +
        "//////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////" +
        "////////////////////////////////////////////////////////////////////////////////////////////////////");
    const int GoogleX = 824;
    const int LabelX = 797, RememberX = 814, WordsX = 890;
    const int LabelY = 288, RememberY = 346, WordsY = 380; // only the distances between them count
    const double Alike = 0.95;

    // The middle of "Log in" when both fields are filled, or Point.Empty.
    public static Point Find(Bitmap picture, double zoom) { return Look(picture, zoom, false); }

    // The middle of the white "Google" button on the same page, whatever is in the fields. For accounts without a password.
    public static Point FindGoogle(Bitmap picture, double zoom) { return Look(picture, zoom, true); }

    static Point Look(Bitmap picture, double zoom, bool google)
    {
        if (Math.Abs(zoom - 1) > 0.01 || Math.Abs(picture.Width - Width) > 2 || picture.Height < 700) return Point.Empty;
        var part = new Rectangle(Left, 0, Wide, picture.Height);
        var p = new byte[part.Width * part.Height * 4];
        BitmapData data = picture.LockBits(part, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try { for (int y = 0; y < part.Height; y++) Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), p, y * part.Width * 4, part.Width * 4); }
        finally { picture.UnlockBits(data); }

        for (int y = 100; y < part.Height - 160; y++)
        {
            if (Label.At(p, part, LabelX, y) <= Alike) continue;
            if (Near(Remember, p, part, RememberX, y + RememberY - LabelY) == 0) return Point.Empty;
            int words = Near(Words, p, part, WordsX, y + WordsY - LabelY);
            if (words == 0 || !Popup.Gold(p, part, 820, words) || !Popup.Gold(p, part, 1000, words)) return Point.Empty;
            if (google)
            {
                for (int g = words + 40; g < words + 90 && g + GoogleWords.H < part.Height; g++)
                    if (GoogleWords.At(p, part, GoogleX, g) > Alike) return new Point(GoogleX + GoogleWords.W / 2, g + GoogleWords.H / 2);
                return Point.Empty;
            }
            // Light letters in the field above the label, and light dots in the one below it.
            if (Light(p, part, y - 28, y - 14) < 20 || Light(p, part, y + 26, y + 38) < 20) return Point.Empty;
            return new Point(WordsX + Words.W / 2, words + Words.H / 2);
        }
        return Point.Empty;
    }

    // A line can be a pixel higher or lower.
    static int Near(Popup.Piece piece, byte[] p, Rectangle part, int x, int y)
    {
        for (int d = 0; d < 5; d++) { int at = y + (d + 1) / 2 * (d % 2 == 0 ? 1 : -1); if (piece.At(p, part, x, at) > Alike) return at; }
        return 0;
    }

    static int Light(byte[] p, Rectangle part, int top, int bottom)
    {
        int n = 0;
        for (int y = top; y < bottom; y++) for (int x = 804; x < 955; x++) { int i = (y * part.Width + x - part.X) * 4; if (p[i] + p[i + 1] + p[i + 2] > 450) n++; }
        return n;
    }
}

// The small window "Information" with the button "OK", in which the game says that something did not work. Its print is too small for the
// text recognition of Windows, so the one message that matters is known by its picture, as the buttons are.
static class GameSays
{
    static readonly Popup.Piece Title = new Popup.Piece(80, 18,
        "Li8uLy4vLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4tLi0uLS4tLi0uLS4tLi0uLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0uLi4uLi4uLi4uLS4uLi0uLS4tLi0uLS0tLS0tLS0tLS" +
        "0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0sLSwtLCwsLCwsLCwsLC4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi4uLi0uLi4tLi0uLS4tLi0tLS4tLS0tLS0tLS0tLS0tLS0tLS0t" +
        "LS0tLS0tLS0tLS0tLSwtLi5f2KIuLi4uLi4uLi4tLrrs4nMtLi0uLS4tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLXLizC0tLS0tLC0sLSwtLC0sLCwsLCwuL1/Yoi4uLi4uLi4uLi6i4n" +
        "MuLi4uLi4uLi4uLi4uLi4uLi4uLi0uLS4tLi0uLS4tLi0uLS6i2F4tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS4uX9iiLi0uLS4tLi0uLaLYXy0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0t" +
        "LS0tLaLYXi0tLS0tLC0sLSwsLCwsLCwsLCwsLCwsLi5f2KIuouKi5+zicy667OzszC5z4uzs4nMtLrrYwOy6ouKy7OzMXtjs7KItLS3M7Oznji3M7OzszF7Yui0tjufs7NheLV7Yuszs7LotLC0uLl" +
        "/Yoi6i7NhfXtjMLi2i2F8tjueiLS264nItuuy6LS2i7Mwtjufsoi264nItcsAtLbrYXi2i2F4tXti6LaHnji0szNdeXtfsoSyh544sLC4uX9iiLqLnjy4uothfLqLYXy7MzC4uLl/Yoi664nIuLaLi" +
        "cy0uzMwtLnLdji4tLS0ujt1yLaLYXi1e2Lpe2LotLS1y3Y5e2MwtLV7XoiwtLi5f2KIuouJyLi2i4nMtotheXti6LS0tLcy6LbrYXi0touJyLS3Mui0tct2OLS2O5+zs4nItotheLV7XunLioiwtLF" +
        "7XoV7XuSwsXte6LCwuLl/Yoi6i4nMuLqLicy6i2F9f2KIuLi4uzLouutheLi2i4nItLsy6LS1y3Y4tuueOLY7dci2i2F4tXti6ct2OLS0tXtiiXti6LSxe17osLS4uX9iiLqLicy4touJzLaLYXy3M" +
        "zC0tLV7Yoi262F4tLaLici0tzLotLXLdjl7Yoi0tjt1yLaLYXi1e2Lpe17osLSxy3Y5e17osLF7XuiwsLi5f2KIuouJzLi6i4nMuothfLo/noi4uuthfLrrYXi4touJzLS7Mui0uct2OLszMLV/Y4n" +
        "ItouJyLV7Yui2i544tLczMLV7Yui0sXte6LC0uLl7Yoi6i4nIuLaLici2i2F4tLY7n7OzYXi0tutheLS2i4nItLcy6LS1y3Y4tcuLs57Ldci1e1+zMXte5LSyh7OzszCwsXte5LCxe17osLC4uLi4u" +
        "Li4uLi4uLi4uLi4uLi4uLi4tLi0uLS4tLi0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0sLSwtLC0sLSwsLi4tLi4uLS4tLi0uLS4tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS" +
        "0tLS0tLS0tLS0tLS0tLS0tLC0sLSwtLC0sLCwsLCwsLCwsLCwsLCwsLCwuLi4uLi4uLi4uLi4uLi4uLi4uLi4uLS4uLi0uLS4tLi0uLS4tLi0tLS4tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0t" +
        "LC0sLSwtLC0sLC0uLS4tLi0tLS4tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLC0sLSwtLC0sLCwsLCwsLCwsLCwsLCwsLCwsLCws");
    // "Too many login attempts."
    static readonly Popup.Piece Many = new Popup.Piece(122, 14,
        "LS0tLS0tLS0tLS0tLS0tLS0tLC0sLSwtLC0sLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwrLCssKywrLCssKywrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKy" +
        "srKisqKyorKistLi0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLC0sLSwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCssLCwrLCssKywrLCssKywrLCssKywrLCsrKywr" +
        "KysrKysrKysrKysrKysrKysrKy0tLS0tLS0tLS0tLS0tLC0sLSwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwrLCssKywrLCsrKywrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKy" +
        "srKysrKysrKysrKysrKysrKisqKyorKisqKioqLY7n7Ozs7OeOLS0tLS0tLS0tLS0tLS0tLS0sLSwtLC0sLSwsLCwsLCwsLCwsLCwsLF7SjiwsLCwsLCwsLCwsLLnXXSwrLCssKywrLCssKywrctdy" +
        "K3LXcissKysrKysrKysrKysrKysrKysrKyu5uSsrKysrKysrKystLS0turotLS0tLS0tLSwtLC0sLSwtLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsXtKOKywrLCssKysrKysrKysrKysrKysrKy" +
        "srKysrKyty13IrctdxKysrKysrKysrKysrKysrKysrKysrK7m5KisqKyorKioqKi0uLS26ui2O5+znji2i7Ozici0tLaLS2OzMzOzXXqHs7OeOctfY7Oem16EsXtKOLCxe0o4sjufs545e1+zs4rzs" +
        "zHLX1+znjiwsK13X7OzMK8zs7MzM7OzMLLns7Ndducbi7MDX7Mxd1+zs7KGN5+znjbns7KErKysrLS0tLbq6XteiLaHXkt2OLLnMLCwsoeeOcuKhXtehLCwsocxy4qEsucyhzCyN0l0sK13SjV3XoS" +
        "uh18bMK6HXXbnMcuKhK7nMKysrKysrXdKNctdxK3HXcSuhzCsrubm54nGN4o1x3abXoSqN3XG5uSqN3XEqKioqKiotLS0turqO3XItcti82F4tjtJeLS2i115y3Y4tzLpe1+zs15LdjiyhzHLXcrq6" +
        "LCwsXtKOjt1yLHLXzMwsoddducxy3Y0socwrLCssoezs7KFy13IrctdyK8zs7OzszLnMK43dcV3XtNehK13Xobm5Kyu5110rKysrKy0tLS26uo7dci1y17zXXi2O0l4sLKHXXnLdjizMuszMLKHXkt" +
        "2OLKHMLLmq0o4rLCte0o6N3XIrctee4uznjSu5zHLdjSuhzCsrK43ijV3XoXLXcStx13ErzLkrKysrucwrjd1xXde016EqXdehubkqKyqN56EqKioqLS0tLbq6XtiiLbrYkt2OLczMLS0totdect2O" +
        "Lcy6zKIszNeS3Y4socwsjtK/LCwsLF7XoV7XoSy616bGLCwsLLnMct2NLKHMKywrjdJdjeehct2NK3LdjSuh4nIrLCu5zCuN3XFd17TXoSuN3XG5zCsrKyu5uXHiuSstLS0turosjufs4nIsouzs11" +
        "4sLCyh115y3Y4szLqO5+yy3bDdjiuhzCxd16EsKywrLLnnjY3n7OJyjefs7Ndducxy3Y0rocwrKysrzOzXwMwruezicbns4nG57OzicbnMK43dcV3XtNfs7OyhK3Di7NPn7NddcOK5Ki0tLS0tLS0t" +
        "LS0tLS0tLS0tLS0tLS0sLSwtLCwsLCwsLCwsLCwsLCwsLHLXciwsLCwsLCwsLCwsLCyNxite0o4rLCssKywrLCssKywrLCssKywrKysrKysrKysrKysrKysrKysrKytd16ErKysrKysrKysrKysqKy" +
        "orLS0tLS0tLS0tLSwtLC0sLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCyh7KErLCssKywrKyssKysrK4Hd7Oy5KysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrKysrK13XoSorKisq" +
        "KyorKioqKioqKiotLS0tLS0tLS0tLS0tLS0tLS0tLS0tLC0sLSwtLC0sLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwrLCwsKywrLCssKywrLCssKywrLCssKywrKyssKysrKysrKy" +
        "srKysrKysrKysrKysrKysrKysrKw==");
    const int TitleX = 450, ManyX = 462;

    // Is that window there, with whatever message?
    public static bool Shown(Bitmap picture, double zoom) { return !Popup.Seek(Title, picture, zoom, new Rectangle(TitleX - 30, 150, 61, 350), 0.93).IsEmpty; }
    public static bool TooMany(Bitmap picture, double zoom) { return !Popup.Seek(Many, picture, zoom, new Rectangle(ManyX - 4, 200, 9, 350), 0.9).IsEmpty; }
}
