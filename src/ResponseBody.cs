using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace HuaZhi
{
    static class ResponseBody
    {
        public static async Task<byte[]> ReadBounded(HttpResponseMessage response, int max, CancellationToken ct, Action<int> progress)
        {
            if (response.Content.Headers.ContentLength > max) throw new InvalidDataException();
            using (ct.Register(response.Dispose))
            using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            using (var data = new MemoryStream())
            {
                var buffer = new byte[8192];
                int read, last = -1;
                while ((read = await stream.ReadAsync(buffer,0,buffer.Length,ct).ConfigureAwait(false)) != 0)
                {
                    if (data.Length + read > max) throw new InvalidDataException();
                    data.Write(buffer,0,read);
                    int percent = (int)(data.Length * 100 / max);
                    if (progress != null && percent != last) progress(percent);
                    last = percent;
                }
                ct.ThrowIfCancellationRequested();
                return data.ToArray();
            }
        }
    }
}
