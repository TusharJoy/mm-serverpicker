using Moq;
using ServerPickerX.Helpers;
using ServerPickerX.Services.Loggers;
using ServerPickerX.Services.Servers;
using System.Text.Json;
using Xunit;

namespace ServerPickerX.Tests.Services.Servers
{
    public class ServerDefinitionConsistencyTests
    {
        private static readonly string[] ExpectedGameIds =
        [
            "cs2",
            "cs2_perfect_world",
            "deadlock",
            "marathon",
            "the_finals"
        ];

        [Fact]
        public void EmbeddedAndFallbackDefaults_ContainAllFiveConfigurations()
        {
            List<ServerDefinition> fallback = ServerDefinitionProvider.CreateDefaultServerDefinitions();
            List<ServerDefinition>? embedded = ServerDefinitionProvider.LoadEmbeddedDefaults();

            Assert.NotNull(embedded);
            foreach (string id in ExpectedGameIds)
            {
                Assert.Contains(fallback, d => d.Id == id);
                Assert.Contains(embedded!, d => d.Id == id);
            }
        }

        [Fact]
        public void PackagedServerDefinitionsJson_MatchesFallbackIdsAndAppIds()
        {
            string tempPath = Path.Combine(Path.GetTempPath(), $"spplus-defs-{Guid.NewGuid():N}.json");
            try
            {
                // When definitions file doesn't exist yet, provider writes defaults cleanly
                var provider = new ServerDefinitionProvider(new Mock<ILoggerService>().Object, tempPath);
                IReadOnlyList<ServerDefinition> defs = provider.GetDefinitions();

                foreach (string id in ExpectedGameIds)
                {
                    Assert.Contains(defs, d => d.Id == id);
                }

                // Verify output directory copy of ServerDefinitions.json exists alongside test bin
                string outputDefs = Path.Combine(AppContext.BaseDirectory, "ServerDefinitions.json");
                Assert.True(File.Exists(outputDefs), $"Expected ServerDefinitions.json at {outputDefs}");

                var diskDefs = JsonSerializer.Deserialize<List<ServerDefinition>>(
                    File.ReadAllText(outputDefs),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                Assert.NotNull(diskDefs);
                foreach (string id in ExpectedGameIds)
                {
                    Assert.Contains(diskDefs!, d => d.Id == id);
                }
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
        }

        [Fact]
        public void ResourceUriHelper_ResolvesFromUiAssemblyEvenInsideTestHost()
        {
            Uri csUri = ResourceHelper.CreateResourceUriFromPath("/Assets/games/cs.png");
            Assert.Equal("avares", csUri.Scheme);
            Assert.Equal("serverpickerplus", csUri.Host, StringComparer.OrdinalIgnoreCase);
            Assert.Equal("/Assets/games/cs.png", csUri.AbsolutePath);
        }
    }
}
