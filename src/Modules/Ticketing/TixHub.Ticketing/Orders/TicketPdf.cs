using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using QRCoder;
using TixHub.BuildingBlocks.Diagnostics;

namespace TixHub.Ticketing.Orders;

internal static class QrImage
{
    public static byte[] Png(string code)
    {
        using var data = QRCodeGenerator.GenerateQrCode(code, QRCodeGenerator.ECCLevel.M);
        using var png = new PngByteQRCode(data);
        return png.GetGraphic(8);
    }
}

internal sealed record GetOrderPdfQuery(Guid CustomerId, Guid OrderId) : IRequest<Result<byte[]>>;

/// <summary>One PDF for an order, a page for each ticket, with the QR code (US-7.2).</summary>
internal sealed class GetOrderPdfHandler(TicketingDb db, ICatalogEvents catalog)
    : IRequestHandler<GetOrderPdfQuery, Result<byte[]>>
{
    static GetOrderPdfHandler() => GlobalFontSettings.UseWindowsFontsUnderWindows = true;

    /// <summary>Drawn as squares, so the PDF needs no image reader.</summary>
    private static void DrawQr(XGraphics g, string code, double x, double y, double size)
    {
        using var data = QRCodeGenerator.GenerateQrCode(code, QRCodeGenerator.ECCLevel.M);
        var modules = data.ModuleMatrix;
        var cell = size / modules.Count;
        for (var row = 0; row < modules.Count; row++)
        {
            for (var col = 0; col < modules.Count; col++)
            {
                if (modules[row][col])
                {
                    g.DrawRectangle(XBrushes.Black, x + col * cell, y + row * cell, cell + 0.2, cell + 0.2);
                }
            }
        }
    }

    public async Task<Result<byte[]>> Handle(GetOrderPdfQuery query, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking().SingleOrDefaultAsync(
            o => o.Id == query.OrderId && o.CustomerId == query.CustomerId, cancellationToken);
        if (order is null)
        {
            return Error.NotFound("Order not found");
        }

        var tickets = await db.Tickets.AsNoTracking()
            .Where(t => t.OrderId == order.Id && t.InvalidatedAt == null).OrderBy(t => t.SeatLabel).ToListAsync(cancellationToken);
        if (tickets.Count == 0)
        {
            return Error.Conflict("order_state_invalid", "This order has no tickets", new { state = order.Status.ToString() });
        }

        // The time and place are read now, so a change by the organizer shows up in the file.
        var brief = await catalog.GetAsync(order.EventId, cancellationToken);

        using var pdf = new PdfDocument();
        pdf.Info.Title = $"Tickets for {order.EventTitle}";
        foreach (var ticket in tickets)
        {
            var page = pdf.AddPage();
            page.Size = PdfSharp.PageSize.A5;
            using var g = XGraphics.FromPdfPage(page);
            var title = new XFont("Arial", 20, XFontStyleEx.Bold);
            var text = new XFont("Arial", 12, XFontStyleEx.Regular);
            var mono = new XFont("Courier New", 9, XFontStyleEx.Regular);

            g.DrawString("TixHub", text, XBrushes.Gray, new XPoint(40, 50));
            g.DrawString(order.EventTitle, title, XBrushes.Black, new XPoint(40, 85));
            var y = 120;
            if (brief is not null)
            {
                g.DrawString($"When: {brief.StartsAt.UtcDateTime:f} UTC", text, XBrushes.Black, new XPoint(40, y));
                g.DrawString($"Where: {brief.Venue}, {brief.City}", text, XBrushes.Black, new XPoint(40, y + 20));
                y += 50;
            }

            g.DrawString($"Seat: {ticket.SeatLabel}", text, XBrushes.Black, new XPoint(40, y));
            DrawQr(g, ticket.Code, 40, y + 25, 180);
            g.DrawString(ticket.Code, mono, XBrushes.Black, new XPoint(40, y + 225));
        }

        using var output = new MemoryStream();
        pdf.Save(output);
        return output.ToArray();
    }
}
