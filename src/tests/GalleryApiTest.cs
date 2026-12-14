using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Windows.Media.Imaging;
using System.Web.Script.Serialization;

public class TestEnvelope { public TestPayload data; }
public class TestPayload { public TestPage Page; }
public class TestPage { public List<TestCharacter> characters; }
public class TestCharacter { public TestName name; public TestImage image; public string siteUrl; public TestMedia media; }
public class TestName { public string full; public string native; }
public class TestImage { public string large; }
public class TestMedia { public List<TestMediaNode> nodes; }
public class TestMediaNode { public TestTitle title; }
public class TestTitle { public string romaji; public string english; }

public static class GalleryApiTest
{
    private const string Query =
        "query ($page: Int) { Page(page: $page, perPage: 1) { characters(sort: FAVOURITES_DESC) { " +
        "name { full native } image { large } siteUrl media(perPage: 1, sort: POPULARITY_DESC) { " +
        "nodes { title { romaji english } } } } } }";

    public static void Main()
    {
        try
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["query"] = Query;
            body["variables"] = new Dictionary<string, object> { { "page", 88 } };
            byte[] payload = Encoding.UTF8.GetBytes(serializer.Serialize(body));
            Console.WriteLine("body=" + serializer.Serialize(body));

            HttpWebRequest request = (HttpWebRequest)WebRequest.Create("https://graphql.anilist.co");
            request.Method = "POST";
            request.ContentType = "application/json";
            request.Accept = "application/json";
            request.UserAgent = "CatNest/1.0";
            request.Timeout = 15000;
            request.ReadWriteTimeout = 15000;
            request.ContentLength = payload.Length;
            using (Stream stream = request.GetRequestStream()) stream.Write(payload, 0, payload.Length);

            string json;
            using (WebResponse response = request.GetResponse())
            using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                json = reader.ReadToEnd();
            Console.WriteLine("json=" + json);

            TestEnvelope envelope = serializer.Deserialize<TestEnvelope>(json);
            Console.WriteLine("data null=" + (envelope == null || envelope.data == null) +
                " page null=" + (envelope == null || envelope.data == null || envelope.data.Page == null));
            TestCharacter character = envelope.data.Page.characters[0];
            Console.WriteLine("name=" + character.name.full + " image=" + character.image.large);

            HttpWebRequest imageRequest = (HttpWebRequest)WebRequest.Create(character.image.large);
            imageRequest.Method = "GET";
            imageRequest.UserAgent = "CatNest/1.0";
            imageRequest.Accept = "image/*";
            imageRequest.Timeout = 20000;
            imageRequest.ReadWriteTimeout = 20000;
            byte[] data;
            using (WebResponse response = imageRequest.GetResponse())
            using (Stream input = response.GetResponseStream())
            using (MemoryStream output = new MemoryStream())
            {
                byte[] buffer = new byte[8192];
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0) output.Write(buffer, 0, read);
                data = output.ToArray();
            }
            Console.WriteLine("image bytes=" + data.Length);
            using (MemoryStream stream = new MemoryStream(data))
            {
                BitmapImage bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                bitmap.Freeze();
                Console.WriteLine("decoded=" + bitmap.PixelWidth + "x" + bitmap.PixelHeight);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex.ToString());
            Environment.ExitCode = 1;
        }
    }
}
