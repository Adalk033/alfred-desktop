using System.Runtime.InteropServices;
using System.Text;
using Alfred.UI.Models;
namespace Alfred.UI.Services;

public static class LocalPdfExtractor
{
    private static readonly object Gate = new();
    [DllImport("pdfium.dll", CallingConvention = CallingConvention.Cdecl)] private static extern void FPDF_InitLibrary();
    [DllImport("pdfium.dll", CallingConvention = CallingConvention.Cdecl)] private static extern void FPDF_DestroyLibrary();
    [DllImport("pdfium.dll", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr FPDF_LoadMemDocument64(IntPtr data, nuint size, IntPtr password);
    [DllImport("pdfium.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int FPDF_GetPageCount(IntPtr document);
    [DllImport("pdfium.dll", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr FPDF_LoadPage(IntPtr document, int index);
    [DllImport("pdfium.dll", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr FPDFText_LoadPage(IntPtr page);
    [DllImport("pdfium.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int FPDFText_CountChars(IntPtr text);
    [DllImport("pdfium.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int FPDFText_GetText(IntPtr text, int start, int count, [Out] byte[] result);
    [DllImport("pdfium.dll", CallingConvention = CallingConvention.Cdecl)] private static extern void FPDFText_ClosePage(IntPtr text);
    [DllImport("pdfium.dll", CallingConvention = CallingConvention.Cdecl)] private static extern void FPDF_ClosePage(IntPtr page);
    [DllImport("pdfium.dll", CallingConvention = CallingConvention.Cdecl)] private static extern void FPDF_CloseDocument(IntPtr document);
    public static PdfExtractResponse? Extract(string filename, byte[] bytes, bool chunks)
    {
        if (bytes.Length > 32 * 1024 * 1024) throw new IOException("PDF supera 32 MiB.");
        lock (Gate)
        {
            var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned); IntPtr document = IntPtr.Zero;
            try
            {
                FPDF_InitLibrary(); document = FPDF_LoadMemDocument64(handle.AddrOfPinnedObject(), (nuint)bytes.Length, IntPtr.Zero);
                if (document == IntPtr.Zero) throw new IOException("PDF inválido o protegido por contraseña.");
                var result = new PdfExtractResponse { Filename = filename, Pages = FPDF_GetPageCount(document) }; var text = new StringBuilder();
                for (int i = 0; i < result.Pages; ++i)
                {
                    IntPtr page = FPDF_LoadPage(document, i), content = IntPtr.Zero;
                    try
                    {
                        if (page == IntPtr.Zero) throw new IOException("No se pudo leer una página PDF."); content = FPDFText_LoadPage(page);
                        if (content == IntPtr.Zero) throw new IOException("No se pudo extraer texto PDF.");
                        int length = FPDFText_CountChars(content); if (length < 0 || length > 4 * 1024 * 1024) throw new IOException("Página PDF demasiado grande.");
                        byte[] buffer = new byte[(length + 1) * 2]; int count = FPDFText_GetText(content, 0, length, buffer);
                        string part = Encoding.Unicode.GetString(buffer, 0, Math.Max(0, count - 1) * 2);
                        if (text.Length + part.Length > 4 * 1024 * 1024) throw new IOException("Texto PDF demasiado grande."); text.AppendLine(part);
                        if (chunks) result.Chunks.Add(new PdfExtractChunk { PageStart = i + 1, PageEnd = i + 1, Text = part });
                    }
                    finally { if (content != IntPtr.Zero) FPDFText_ClosePage(content); if (page != IntPtr.Zero) FPDF_ClosePage(page); }
                }
                result.Text = text.ToString(); return result; // No fabricated token count; server counts the composed request.
            }
            finally { if (document != IntPtr.Zero) FPDF_CloseDocument(document); FPDF_DestroyLibrary(); handle.Free(); }
        }
    }
}
