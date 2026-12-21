using CommandLine;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Text;

namespace RecRoomOculusDownloader
{
    internal class Program
    {
        public class Options
        {
            [Option('t', "accessToken", Required = true, HelpText = "Your Oculus platform utlilty token. Generate one at https://developers.meta.com/vr/manage/settings/general")]
            public required string AccessToken { get; set; }
            [Option('i', "id", Required = true, HelpText = "The id of the version you are trying to download, e.g. 26445776625041820")]
            public required long Id { get; set; }
        }
        static void Main(string[] args)
        {
            Parser.Default.ParseArguments<Options>(args)
                .WithParsed<Options>(o =>
                {
                    Run(o.AccessToken, o.Id);
                });
        }

        static void Run(string token, long id)
        {
            HttpClient client = new();
            // using a reference for the cleint is most definitely not needed
            if (!DownloadAPK(ref client, token, id))
            {
                client.Dispose();
                return;
            }

            DownloadOBB(ref client, token, id);
            client.Dispose();
        }

        static bool DownloadAPK(ref HttpClient client, string token, long id)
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
            using var source = response.Content.ReadAsStream();
            using var dest = File.Create("RecRoom_OculusAndroid.apk");
            source.CopyTo(dest);
            Console.WriteLine("[*] Downloaded RecRoom_OculusAndroid.apk");
            return true;
        }

        static bool DownloadOBB(ref HttpClient client, string token, long id)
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
            using var source = obbResponse.Content.ReadAsStream();
            using var dest = File.Create(filename.ToString());
            source.CopyTo(dest);
            return true;
        }
    }
}
