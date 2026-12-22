using CommandLine;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace OculusVersionDownloader
{
    internal class Program
    {
        public class Options
        {
            [Option('t', "accessToken", Required = false, HelpText = "This is required, but it can be set via env. Your Oculus platform utlilty token. Generate one at https://developers.meta.com/vr/manage/settings/general")]
            public string? AccessToken { get; set; }

            [Option('i', "id", Required = true, HelpText = "The id of the version you are trying to download, e.g. 26445776625041820")]
            public required long Id { get; set; }

            [Option("hash", Required = false, HelpText = "Should OVD hash the download.")]
            public bool Hash { get; set; } = false;
        }
        static void Main(string[] args)
        {
            DotEnv.Load(".env");
            Parser.Default.ParseArguments<Options>(args)
                .WithParsed(static o =>
                {
                    string? token = o.AccessToken ?? Environment.GetEnvironmentVariable("META_ACCESS_TOKEN");
                    if (token is null)
                    {
                        Console.WriteLine("[!] Please provide a access token either through the CLI arguments or through environment variables.");
                        return;
                    }
                    Run(o, token);
                });
        }

        static void Run(Options o, string token)
        {
            using HttpClient client = new();
            if (!DownloadAPK(client, token, o.Id, o.Hash))
            {
                client.Dispose();
                return;
            }

            DownloadOBB(client, token, o.Id, o.Hash);
        }

        static bool DownloadAPK(HttpClient client, string token, long id, bool shouldHash)
        {
            string url = $"https://securecdn.oculus.com/binaries/download?id={id}&access_token={token}";
            using var response = client.Send(new HttpRequestMessage(HttpMethod.Get, url), HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            var headers = response.Content.Headers;
            string? contentType = headers.ContentType?.MediaType;
            var disposition = headers.ContentDisposition;
            string filename = disposition?.FileNameStar ?? disposition?.FileName ?? $"{id}.apk";
            if (!IsValidFilename(filename, "apk"))
            {
                Console.WriteLine($"[!] Meta returned an invalid filename: {filename}");
                return false;
            }
            long? length = headers.ContentLength;
            // funny syntax !=!
            if (contentType is not "application/vnd.android.package-archive")
            {
                Console.WriteLine("[!] Meta didnt return an APK");
                return false;
            }
            Console.WriteLine($"[-] Downloading {filename}");
            using var source = response.Content.ReadAsStream();
            using var dest = File.Create(filename);
            string hash = CopyProgress(source, dest, headers.ContentLength, shouldHash);
            Console.WriteLine($"[*] Downloaded {filename}");
            if (shouldHash)
                Console.WriteLine($"[*] SHA256: {hash}");
            return true;
        }

        static bool DownloadOBB(HttpClient client, string token, long id, bool shouldHash)
        {
            var body = JsonConvert.SerializeObject(new
            {
                doc_id = "4734929166632773",
                variables = new
                {
                    binaryID = id.ToString()
                },
                access_token = token,
            });
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://graph.oculus.com/graphql")
            {
                Content = new StringContent(
                    body,
                    Encoding.UTF8,
                    "application/json"
                )
            };
            using var response = client.Send(request);
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"[!] HTTP {(int)response.StatusCode}: {response.ReasonPhrase}");
                Console.WriteLine(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                return false;
            }
            using var stream = response.Content.ReadAsStream();
            using var reader = new StreamReader(stream);
            using var jsonR = new JsonTextReader(reader);
            var result = JObject.Load(jsonR);

            // this is ass
            try
            {
                var obbBinary = result["data"]?["node"]?["obb_binary"];
                if (obbBinary is null)
                {
                    Console.WriteLine("[!] Could not find obb_binary in response");
                    return false;
                }
                var uri = obbBinary["uri"];
                var filename = obbBinary["file_name"];
                if (uri is null || filename is null)
                {
                    Console.WriteLine("[!] Could not find uri or filename in obb_binary");
                    return false;
                }
                if (!IsValidFilename(filename.ToString(), "obb"))
                {
                    Console.WriteLine($"[!] Meta returned an invalid filename: {filename}");
                    return false;
                }
                string newUri = uri.ToString() + $"&access_token={token}";
                using var obbResponse = client.Send(new HttpRequestMessage(HttpMethod.Get, newUri), HttpCompletionOption.ResponseHeadersRead);
                obbResponse.EnsureSuccessStatusCode();
                var headers = obbResponse.Content.Headers;
                string? contentType = headers.ContentType?.MediaType;
                if (contentType is not "application/octet-stream")
                {
                    Console.WriteLine("[!] Meta did not return an OBB file");
                    return false;
                }
                Console.WriteLine($"[-] Downloading {filename}");
                using var source = obbResponse.Content.ReadAsStream();
                using var dest = File.Create(filename.ToString());
                string hash = CopyProgress(source, dest, headers.ContentLength, shouldHash);
                Console.WriteLine($"[*] Downloaded {filename}");
                if (shouldHash)
                    Console.WriteLine($"[*] SHA256: {hash}");
            }
            catch (InvalidOperationException ex)
            {
                Console.WriteLine($"[!] obb_binary likely doesn't exist {ex.Message}");
                Console.WriteLine("[!] This version may not have an OBB file?");
                return false;
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.Message);
                return false;
            }

            return true;
        }

        // slightly modified to check more
        // https://stackoverflow.com/a/65120669
        static bool IsValidFilename(string name, string extension)
        {
            // empty names are not allowed
            if (string.IsNullOrWhiteSpace(name))
                return false;

            if (name.Length > 255 || Encoding.UTF8.GetByteCount(name) > 255)
                return false;

            // check for characters that are not allowed in a file name
            if (Path.GetInvalidFileNameChars().Any(c => name.Contains(c)))
                return false;

            // https://learn.microsoft.com/en-us/windows/win32/fileio/naming-a-file
            if (name.IndexOfAny(['<', '>', ':', '"', '/', '\\', '|', '?', '*']) >= 0 || name.Any(char.IsControl))
                return false;

            if (!Path.GetExtension(name).Equals(extension, StringComparison.OrdinalIgnoreCase))
                return false;

            name = name.Split('.')[0].TrimEnd();
            // check for reserved names
            if (name.Equals(".", StringComparison.OrdinalIgnoreCase)
                || name.Equals("..", StringComparison.OrdinalIgnoreCase)
                || name.Equals("CON", StringComparison.OrdinalIgnoreCase)
                || name.Equals("PRN", StringComparison.OrdinalIgnoreCase)
                || name.Equals("AUX", StringComparison.OrdinalIgnoreCase)
                || name.Equals("NUL", StringComparison.OrdinalIgnoreCase)
                || name.Equals("CONIN$", StringComparison.OrdinalIgnoreCase)
                || name.Equals("CONOUT$", StringComparison.OrdinalIgnoreCase)
                || name.Equals("COM1", StringComparison.OrdinalIgnoreCase)
                || name.Equals("COM2", StringComparison.OrdinalIgnoreCase)
                || name.Equals("COM3", StringComparison.OrdinalIgnoreCase)
                || name.Equals("COM4", StringComparison.OrdinalIgnoreCase)
                || name.Equals("COM5", StringComparison.OrdinalIgnoreCase)
                || name.Equals("COM6", StringComparison.OrdinalIgnoreCase)
                || name.Equals("COM7", StringComparison.OrdinalIgnoreCase)
                || name.Equals("COM8", StringComparison.OrdinalIgnoreCase)
                || name.Equals("COM9", StringComparison.OrdinalIgnoreCase)
                || name.Equals("COM¹", StringComparison.OrdinalIgnoreCase)
                || name.Equals("COM²", StringComparison.OrdinalIgnoreCase)
                || name.Equals("COM³", StringComparison.OrdinalIgnoreCase)
                || name.Equals("LPT1", StringComparison.OrdinalIgnoreCase)
                || name.Equals("LPT2", StringComparison.OrdinalIgnoreCase)
                || name.Equals("LPT3", StringComparison.OrdinalIgnoreCase)
                || name.Equals("LPT4", StringComparison.OrdinalIgnoreCase)
                || name.Equals("LPT5", StringComparison.OrdinalIgnoreCase)
                || name.Equals("LPT6", StringComparison.OrdinalIgnoreCase)
                || name.Equals("LPT7", StringComparison.OrdinalIgnoreCase)
                || name.Equals("LPT8", StringComparison.OrdinalIgnoreCase)
                || name.Equals("LPT9", StringComparison.OrdinalIgnoreCase)
                || name.Equals("LPT¹", StringComparison.OrdinalIgnoreCase)
                || name.Equals("LPT²", StringComparison.OrdinalIgnoreCase)
                || name.Equals("LPT³", StringComparison.OrdinalIgnoreCase))
                return false;

            return true;
        }
        static string CopyProgress(Stream source, Stream dest, long? length, bool hash = false)
        {
            byte[] buffer = new byte[81920];
            long downloaded = 0;
            int read;

            var stopwatch = Stopwatch.StartNew();
            long lastUpdate = 0;
        
            using var hasher = hash ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;

            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                dest.Write(buffer, 0, read);
                hasher?.AppendData(buffer, 0, read);
                downloaded += read;

                if (stopwatch.ElapsedMilliseconds - lastUpdate < 250 && downloaded != length)
                    continue;

                lastUpdate = stopwatch.ElapsedMilliseconds;

                double speed = downloaded / stopwatch.Elapsed.TotalSeconds;
                double MBps = speed / 1024 / 1024;

                if (length is > 0)
                {
                    double percent = downloaded * 100.0 / length.Value;
                    int fill = Math.Clamp((int)(percent / 100 * 30), 0, 30);
                    string bar = new string('█', fill) + new string('░', 30 - fill);

                    Console.Write(
                        $"\r[-] [{bar}] {percent:F2}%\t{MBps:F2} MB/s\t{downloaded/1024/1024:F2} MB / {length/1024/1024:F2} MB\t"
                    );
                }
                else
                {
                    Console.Write(
                        $"\r[-] {downloaded / 1024/1024:F2} MB\t{MBps:F2} MB/s\t"
                    );
                }
            }

            Console.WriteLine();
            return hasher != null ? Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant() : "";
        }
    }
}
