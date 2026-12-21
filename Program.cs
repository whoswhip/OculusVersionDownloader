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

            // the ids will be fetched from the oculusdb api
            // [Option('i', "id", Required = true, HelpText = "The id of the version you are trying to download, e.g. 26445776625041820")]
            // public required long Id { get; set; }

            // hashing will be forced
            // [Option("hash", Required = false, HelpText = "Should OVD hash the download.")]
            // public bool Hash { get; set; } = false;
        }
        static async Task Main(string[] args)
        {
            DotEnv.Load(".env");
            await Parser.Default.ParseArguments<Options>(args)
                .MapResult(
                    static async o =>
                    {
                        string? token = o.AccessToken ?? Environment.GetEnvironmentVariable("META_ACCESS_TOKEN");

                        if (string.IsNullOrEmpty(token))
                        {
                            Console.WriteLine("[!] Please provide an access token.");
                            return;
                        }

                        await Run(o, token);
                    },
                    static errors => Task.CompletedTask
                );
        }
        const string csvHeader = "id,createdAt,versionCode,apkHash,obbHash";
        static async Task Run(Options o, string token)
        {
            // id <created_at, versionCode, apkHash, obbHash>
            // byte array for the hash since it should use less memory
            Dictionary<long, Tuple<long, int, byte[], byte[]>> completedVersions = [];
            if (File.Exists("completed.csv"))
            {
                foreach (string line in File.ReadLines("completed.csv"))
                {
                    if (line == csvHeader)
                        continue;
                    var values = line.Split(",");
                    if (values.Length != 5)
                        continue;
                    if (!long.TryParse(values[0], out long id))
                        continue;
                    if (!long.TryParse(values[1], out long createdAt))
                        continue;
                    if (!int.TryParse(values[2], out int versionCode))
                        continue;
                    byte[] apkHash = Convert.FromHexString(values[3]);
                    byte[] obbHash = Convert.FromHexString(values[4]);
                    completedVersions[id] = new(createdAt, versionCode, apkHash, obbHash);
                }
            }
            else
                File.WriteAllText("completed.csv", csvHeader + "\n");

            using HttpClient client = new();
            string res = await client.GetStringAsync("https://oculusdb.rui2015.me/api/v1/versions/2173678582678296?onlydownloadable=true");
            JArray json = JArray.Parse(res);
            foreach (var version in json)
            {
                long? createdAt = (long?)version["created_date"];
                int? versionCode = (int?)version["versionCode"];
                long? id = (long?)version["id"];
                if (id is null || versionCode is null || createdAt is null)
                    continue;
                if (completedVersions.ContainsKey((long)id))
                    continue;
                byte[] hash = Convert.FromHexString("68656C6C6F2074686973206973206120706C616365686F6C6465722031323334");
                completedVersions[(long)id] = new((long)createdAt, (int)versionCode, hash, []);
                File.AppendAllText("completed.csv", $"{id},{createdAt},{versionCode},{Convert.ToHexString(hash)},\n");
            }

            // if (!DownloadAPK(client, token, id, true))
            //     return;

            // DownloadOBB(client, token, id, true);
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
            if (filename.Length > 255 || filename.Split('.')[^1].ToLowerInvariant() != "apk")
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
                if (filename.ToString().Length > 255 || filename.ToString().Split('.')[^1].ToLowerInvariant() != "obb")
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
