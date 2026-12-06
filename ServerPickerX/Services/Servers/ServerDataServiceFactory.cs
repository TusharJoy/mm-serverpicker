using Microsoft.Extensions.DependencyInjection;
using ServerPickerX.Services.Loggers;
using ServerPickerX.Services.MessageBoxes;
using System;
using System.Net.Http;

namespace ServerPickerX.Services.Servers
{
    public interface IServerDataServiceFactory
    {
        IServerDataService CreateForGameMode(string gameMode);
    }

    public sealed class ServerDataServiceFactory : IServerDataServiceFactory
    {
        private readonly ServerDefinitionProvider _definitionProvider;
        private readonly ILoggerService _logger;
        private readonly IMessageBoxService _messageBoxService;
        private readonly HttpClient _httpClient;
        private readonly bool _useMockData;

        public ServerDataServiceFactory(
            ServerDefinitionProvider definitionProvider,
            ILoggerService logger,
            IMessageBoxService messageBoxService,
            HttpClient httpClient,
            bool useMockData = false)
        {
            _definitionProvider = definitionProvider;
            _logger = logger;
            _messageBoxService = messageBoxService;
            _httpClient = httpClient;
            _useMockData = useMockData;
        }

        public IServerDataService CreateForGameMode(string gameMode)
        {
            ServerDefinition? definition = _definitionProvider.GetServerDefinitionByGameMode(gameMode)
                                           ?? _definitionProvider.GetDefinitions()[0];

            return _useMockData
                ? new MockServerDataService(definition)
                : new ConfiguredServerDataService(definition, _logger, _messageBoxService, _httpClient);
        }
    }
}
