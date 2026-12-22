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

                        await Run(token);
                    },
                    static errors => Task.CompletedTask
                );
        }
        const string csvHeader = "id,createdAt,versionCode,apkHash,obbHash";
        static async Task Run(string token)
        {
            var completedVersions = ParseCompleted();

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
                string? apkHash = await DownloadAPK(client, token, (long)id);
                if (apkHash is null)
                    continue;
                string? obbHash = await DownloadOBB(client, token, (long)id);
                completedVersions[(long)id] = new((long)createdAt, (int)versionCode, Convert.FromHexString(apkHash), Convert.FromHexString(obbHash ?? ""));
                File.AppendAllText("completed.csv", $"{id},{createdAt},{versionCode},{apkHash},{obbHash}\n");
            }
        }

        static Dictionary<long, Tuple<long, int, byte[], byte[]>> ParseCompleted()
        {
            // id <created_at, versionCode, apkHash, obbHash>
            // byte array for the hash since it should use less memory
            Dictionary<long, Tuple<long, int, byte[], byte[]>> cv = [];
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
                    cv[id] = new(createdAt, versionCode, apkHash, obbHash);
                }
            }
            else
                File.WriteAllText("completed.csv", csvHeader + "\n");
            return cv;
        }

        // TODO: bring this to the main branch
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

        static async Task<string?> DownloadAPK(HttpClient client, string token, long id)
        {
            string url = $"https://securecdn.oculus.com/binaries/download?id={id}&access_token={token}";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            var headers = response.Content.Headers;
            string? contentType = headers.ContentType?.MediaType;
            var disposition = headers.ContentDisposition;
            string filename = disposition?.FileNameStar ?? disposition?.FileName ?? $"{id}.apk";
            if (filename.Length >= 2 && filename[0] == '"' && filename[^1] == '"')
                filename = filename[1..^1];
            if (!IsValidFilename(filename, ".apk"))
            {
                Console.WriteLine($"[!] Meta returned an invalid filename: {filename}");
                return null;
            }
            // funny syntax !=!
            if (contentType is not "application/vnd.android.package-archive")
            {
                Console.WriteLine("[!] Meta didnt return an APK");
                return null;
            }
            Console.WriteLine($"[-] Downloading {filename}");
            string hash = await Download(response.Content, $"rrba-oculus/{id}/{filename}");
            Console.WriteLine($"[*] Downloaded {filename}");
            Console.WriteLine($"[*] SHA256: {hash}");
            return hash;
        }

        static async Task<string?> DownloadOBB(HttpClient client, string token, long id)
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
            using var response = await client.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"[!] HTTP {(int)response.StatusCode}: {response.ReasonPhrase}");
                Console.WriteLine(await response.Content.ReadAsStringAsync());

                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync();
            using var reader = new StreamReader(stream);
            using var jsonR = new JsonTextReader(reader);

            var result = await JObject.LoadAsync(jsonR);

            try
            {
                // this is ass
                var obbBinary = result["data"]?["node"]?["obb_binary"];
                if (obbBinary is null)
                {
                    Console.WriteLine("[!] Could not find obb_binary in response");
                    return null;
                }
                var uri = obbBinary["uri"];
                var filename = obbBinary["file_name"];
                if (uri is null || filename is null)
                {
                    Console.WriteLine("[!] Could not find uri or filename in obb_binary");
                    return null;
                }
                if (!IsValidFilename(filename.ToString(), ".obb"))
                {
                    Console.WriteLine($"[!] Meta returned an invalid filename: {filename}");
                    return null;
                }
                string newUri = uri.ToString() + $"&access_token={token}";
                using var obbResponse = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, newUri), HttpCompletionOption.ResponseHeadersRead);
                obbResponse.EnsureSuccessStatusCode();
                var headers = obbResponse.Content.Headers;
                string? contentType = headers.ContentType?.MediaType;
                if (contentType is not "application/octet-stream")
                {
                    Console.WriteLine("[!] Meta did not return an OBB file");
                    return null;
                }
                Console.WriteLine($"[-] Downloading {filename}");
                string hash = await Download(obbResponse.Content, $"rrba-oculus/{id}/{filename}");
                Console.WriteLine($"[*] Downloaded {filename}");
                Console.WriteLine($"[*] SHA256: {hash}");
                return hash;
            }
            catch (InvalidOperationException ex)
            {
                Console.WriteLine($"[!] obb_binary likely doesn't exist {ex.Message}");
                Console.WriteLine("[!] This version may not have an OBB file?");
                return null;
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.Message);
                return null;
            }
        }

        static async Task<string> Download(HttpContent content, string filename)
        {
            string finalPath = Path.GetFullPath(filename);
            Directory.CreateDirectory(Path.GetDirectoryName(finalPath)!);
            string tempPath = Path.Combine(Path.GetDirectoryName(finalPath)!, $"{Guid.NewGuid():N}.part");
            bool tempCreated = false;

            try
            {
                await using var source = await content.ReadAsStreamAsync();
                string hash;
                await using (var dest = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    tempCreated = true;
                    hash = await CopyProgress(source, dest, content.Headers.ContentLength, true);

                    if (content.Headers.ContentLength is long length && dest.Length != length)
                        throw new IOException($"Incomplete download, expected {length} bytes, but got {dest.Length}");
                }
                File.Move(tempPath, finalPath, overwrite: true);
                tempCreated = false;
                return hash;
            }
            finally
            {
                if (tempCreated)
                {
                    try
                    {
                        File.Delete(tempPath);
                    }
                    catch (IOException ex)
                    {
                        Console.WriteLine($"[!] Couldnt delete temp file: {ex.Message}");
                    }
                    catch (UnauthorizedAccessException ex)
                    {
                        Console.WriteLine($"[!] Couldnt delete temp file: {ex.Message}");
                    }
                }
            }
        }

        static async Task<string> CopyProgress(Stream source, Stream dest, long? length, bool hash = false)
        {
            byte[] buffer = new byte[81920];
            long downloaded = 0;
            int read;

            var stopwatch = Stopwatch.StartNew();
            long lastUpdate = 0;
        
            using var hasher = hash ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;

            while ((read = await source.ReadAsync(buffer)) > 0)
            {
                await dest.WriteAsync(buffer.AsMemory(0, read));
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
