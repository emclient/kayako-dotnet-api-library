using System;
using System.Collections.Specialized;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Web;
using KayakoRestApi.Controllers;
using KayakoRestApi.Core.Users;
using NUnit.Framework;

namespace KayakoRestApi.UnitTests.Users
{
    [TestFixture]
    public class UserFormEncodingTests
    {
        [TestCase("user+tag@example.com")]
        [TestCase("user@example.com")]
        [TestCase("A & B + % café")]
        public async Task UserSearchPreservesQuery(string query)
        {
            var form = await CaptureForm("POST", "/Base/UserSearch", users => users.UserSearch(query));

            Assert.That(form.GetValues("query"), Is.EqualTo(new[] { query }));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task SaveUserPreservesAllEmailAddresses(bool update)
        {
            var addresses = new[] { "user+tag@example.com", "user@example.com", "user%2Btag@example.com" };
            var user = new UserRequest { Id = 42, GroupId = 4, FullName = "Test User", EmailAddresses = addresses };
            var form = await CaptureForm(update ? "PUT" : "POST", update ? "/Base/User/42" : "/Base/User/",
                users =>
                {
                    if (update)
                        users.UpdateUser(user);
                    else
                        users.CreateUser(user, "test-password");
                });

            Assert.That(form.GetValues("email[]"), Is.EqualTo(addresses));
            Assert.That(form.GetValues("fullname"), Is.EqualTo(new[] { user.FullName }));
        }

        private static async Task<NameValueCollection> CaptureForm(string method, string endpoint, Action<IUserController> call)
        {
            var portProbe = new TcpListener(IPAddress.Loopback, 0);
            portProbe.Start();
            var port = ((IPEndPoint)portProbe.LocalEndpoint).Port;
            portProbe.Stop();

            var url = $"http://127.0.0.1:{port}/";
            using var listener = new HttpListener();
            listener.Prefixes.Add(url);
            listener.Start();

            var client = new KayakoClient("test-key", "test-secret", url);
            var pendingRequest = listener.GetContextAsync();
            var clientCall = Task.Run(() => call(client.Users));
            var first = await Task.WhenAny(pendingRequest, clientCall, Task.Delay(TimeSpan.FromSeconds(10)));
            if (first == clientCall)
                await clientCall;
            Assert.That(first, Is.SameAs(pendingRequest), "The SDK did not send a request to the loopback server.");

            var context = await pendingRequest;
            string body;
            using (var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8))
                body = await reader.ReadToEndAsync();

            var response = Encoding.UTF8.GetBytes("<users />");
            context.Response.ContentType = "application/xml";
            context.Response.ContentLength64 = response.Length;
            await context.Response.OutputStream.WriteAsync(response, 0, response.Length);
            context.Response.Close();
            await clientCall;

            Assert.That(context.Request.HttpMethod, Is.EqualTo(method));
            Assert.That(context.Request.QueryString["e"], Is.EqualTo(endpoint));
            Assert.That(context.Request.ContentType, Is.EqualTo("application/x-www-form-urlencoded"));
            return HttpUtility.ParseQueryString(body);
        }
    }
}
