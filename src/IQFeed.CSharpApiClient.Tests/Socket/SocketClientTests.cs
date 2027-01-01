using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using IQFeed.CSharpApiClient.Socket;
using NUnit.Framework;

namespace IQFeed.CSharpApiClient.Tests.Socket
{
    public class SocketClientTests
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

        [Test]
        public void ProcessReceive_Should_Not_Nest_When_Data_Is_Already_Waiting()
        {
            // Arrange
            const int bufferSize = 1024;
            var response = string.Concat(Enumerable.Range(0, 2000).Select(i => $"message {i:0000}\r\n"));
            var responseBytes = Encoding.ASCII.GetBytes(response);

            var received = new StringBuilder();
            var deepestNesting = 0;

            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();

            try
            {
                using (var responseSent = new ManualResetEventSlim())
                using (var responseReceived = new ManualResetEventSlim())
                using (var socketClient = new SocketClient("localhost", ((IPEndPoint)listener.LocalEndpoint).Port, bufferSize))
                {
                    socketClient.MessageReceived += (sender, args) =>
                    {
                        // hold the first receive until the whole response is sent, so the next ones find their data waiting
                        responseSent.Wait(Timeout);

                        var nesting = new StackTrace().GetFrames().Count(frame => frame.GetMethod()?.Name == "ProcessReceive");
                        deepestNesting = Math.Max(deepestNesting, nesting);

                        received.Append(Encoding.ASCII.GetString(args.Message, 0, args.Count));
                        if (received.Length >= response.Length)
                            responseReceived.Set();
                    };

                    // Act
                    var serverTask = Task.Run(() =>
                    {
                        using (var server = listener.AcceptTcpClient())
                        {
                            server.GetStream().Write(responseBytes, 0, responseBytes.Length);
                            responseSent.Set();
                            responseReceived.Wait(Timeout);
                        }
                    });

                    socketClient.Connect();
                    var completed = responseReceived.Wait(Timeout);
                    serverTask.Wait(Timeout);

                    // Assert
                    Assert.IsTrue(completed, "The response was not received in time.");
                    Assert.AreEqual(response, received.ToString());
                    Assert.AreEqual(1, deepestNesting);
                }
            }
            finally
            {
                listener.Stop();
            }
        }
    }
}
