using Wurge.Core.Models;

namespace Wurge.Core.Scanning.Files;

/// <summary>Sorts a file into one of the Large Files categories.</summary>
internal static class FileKinds
{
    static readonly Dictionary<string, string> ByExtension = Build(
        ("video", "mp4 mkv avi mov wmv flv webm m4v mpg mpeg ts m2ts mts 3gp vob braw r3d mxf"),
        ("image", "jpg jpeg png gif bmp tif tiff heic raw cr2 cr3 nef arw dng psd psb webp exr xcf"),
        ("audio", "mp3 wav flac aac m4a ogg wma aiff aif opus mid"),
        ("pdf", "pdf"),
        ("archive", "zip rar 7z tar gz bz2 xz tgz zst cab"),
        ("installer", "exe msi msix msixbundle appx appxbundle msu iso img dmg apk"),
        ("document", "doc docx xls xlsx ppt pptx odt ods odp txt rtf csv epub md"),
        ("vm", "vmdk vdi vhd vhdx avhdx qcow2 ova ovf vmem vmsn hdd"),
        ("aimodel", "gguf safetensors ckpt ggml onnx pt pth"));

    static Dictionary<string, string> Build(params (string Kind, string Extensions)[] groups) =>
        groups.SelectMany(g => g.Extensions.Split(' ').Select(e => (Ext: "." + e, g.Kind)))
              .ToDictionary(p => p.Ext, p => p.Kind, StringComparer.OrdinalIgnoreCase);

    public static string Of(string path) => ByExtension.GetValueOrDefault(Path.GetExtension(path), "other");

    public static string Glyph(string kind) => kind switch
    {
        "video" => "film", "image" => "image", "audio" => "music", "archive" => "archive",
        "installer" => "box", "vm" => "disk", "aimodel" => "chip", _ => "doc",
    };

    public static LText Explain(string kind) => kind switch
    {
        "video" => new("A video file. Check that you have watched it or saved it elsewhere before removing it.",
                       "Bir video dosyası. Kaldırmadan önce izlediğinizden veya başka yere kaydettiğinizden emin olun."),
        "image" => new("A large picture or design file.", "Büyük bir resim veya tasarım dosyası."),
        "audio" => new("An audio file.", "Bir ses dosyası."),
        "pdf" => new("A PDF document.", "Bir PDF belgesi."),
        "archive" => new("A compressed archive. If you already extracted it, you may not need the archive.",
                         "Sıkıştırılmış bir arşiv. İçeriğini zaten çıkardıysanız arşive ihtiyacınız kalmamış olabilir."),
        "installer" => new("An installer or disc image. Once the program is installed it is usually not needed.",
                           "Bir kurulum dosyası veya disk görüntüsü. Program kurulduktan sonra genellikle gerekmez."),
        "document" => new("A document of yours.", "Size ait bir belge."),
        "vm" => new("A virtual machine disk. Removing it breaks the virtual machine that uses it.",
                    "Bir sanal makine diski. Kaldırırsanız onu kullanan sanal makine bozulur."),
        "aimodel" => new("An AI model file. You would have to download it again to use it.",
                         "Bir yapay zekâ modeli dosyası. Yeniden kullanmak için tekrar indirmeniz gerekir."),
        _ => new("A large file of yours. Open its folder to check what it is.",
                 "Size ait büyük bir dosya. Ne olduğunu görmek için klasörünü açın."),
    };
}
