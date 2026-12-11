using System.Net;
using octo_fiesta.Services.Common;

namespace octo_fiesta.Tests;

public class HttpResponseStreamTests
{
    [Fact]
    public async Task PeekAsync_TheReadsAfterItStillReturnTheWholeBody()
    {
        var body = Enumerable.Range(0, 10_000).Select(i => (byte)i).ToArray();
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        await using var stream = await HttpResponseStream.CreateAsync(response);

        var head = await stream.PeekAsync(4096);
        Assert.Equal(body[..4096], head);

        // Small reads first (from what was peeked, then across into the rest), then the rest at once.
        var read = new MemoryStream();
        var small = new byte[1000];
        for (var i = 0; i < 5; i++)
        {
            var n = await stream.ReadAsync(small);
            read.Write(small, 0, n);
        }
        await stream.CopyToAsync(read);
        Assert.Equal(body, read.ToArray());
        Assert.Equal(10_000, stream.ContentLength);
    }

    [Fact]
    public async Task PeekAsync_ABodyShorterThanAsked_GivesWhatThereIs()
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 1, 2, 3 }) };
        await using var stream = await HttpResponseStream.CreateAsync(response);
        Assert.Equal(new byte[] { 1, 2, 3 }, await stream.PeekAsync(4096));
        var read = new MemoryStream();
        await stream.CopyToAsync(read);
        Assert.Equal(new byte[] { 1, 2, 3 }, read.ToArray());
    }
}
