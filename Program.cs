using CommandLine;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Diagnostics;
using System.Text;

namespace RecRoomOculusDownloader
{
    internal class Program
    {
        public class Options
        {
            [Option('t', "accessToken", Required = false, HelpText = "This is required, but it can be set via env. Your Oculus platform utlilty token. Generate one at https://developers.meta.com/vr/manage/settings/general")]
            public string? AccessToken { get; set; }

            [Option('i', "id", Required = true, HelpText = "The id of the version you are trying to download, e.g. 26445776625041820")]
            public required long Id { get; set; }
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
                    Run(token, o.Id);
                });
        }

        static void Run(string token, long id)
        {
            using HttpClient client = new();
            if (!DownloadAPK(client, token, id))
            {
                client.Dispose();
                return;
            }

            DownloadOBB(client, token, id);
        }

        static bool DownloadAPK(HttpClient client, string token, long id)
        {
            string url = $"https://securecdn.oculus.com/binaries/download?id={id}&access_token={token}";
            using var response = client.Send(new HttpRequestMessage(HttpMethod.Get, url), HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            var headers = response.Content.Headers;
            string? contentType = headers.ContentType?.MediaType;
            var disposition = headers.ContentDisposition;
            long? length = headers.ContentLength;
            // funny syntax !=!
            if (contentType is not "application/vnd.android.package-archive")
            {
                Console.WriteLine("[!] Meta didnt return an APK");
                return false;
            }
            Console.WriteLine("[-] Downloading RecRoom_OculusAndroid.apk");
            using var source = response.Content.ReadAsStream();
            using var dest = File.Create("RecRoom_OculusAndroid.apk");
            CopyProgress(source, dest, headers.ContentLength);
            Console.WriteLine("[*] Downloaded RecRoom_OculusAndroid.apk");
            return true;
        }

        static bool DownloadOBB(HttpClient client, string token, long id)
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
                CopyProgress(source, dest, headers.ContentLength);
                Console.WriteLine($"[*] Downloaded {filename}");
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
        static void CopyProgress(Stream source, Stream dest, long? length)
        {
            byte[] buffer = new byte[81920];
            long downloaded = 0;
            int read;

            var stopwatch = Stopwatch.StartNew();
            long lastUpdate = 0;

            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                dest.Write(buffer, 0, read);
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
        }
    }
}
