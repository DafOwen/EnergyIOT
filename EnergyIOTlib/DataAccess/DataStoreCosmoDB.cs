using EnergyIOT.Models;
using Microsoft.Azure.Cosmos;
using System.Net;

namespace EnergyIOT.DataAccess
{
    public class DataStoreCosmoDB : IDataStore
    {
        private DatabaseConfig _databaseConfig;

        public void Config(DatabaseConfig dbConfig)
        {
            _databaseConfig = dbConfig;
        }

        public async Task<EnergyPrice> GetPriceItemByDate(DateTime dateToCheckUTC)
        {
            CheckConfig();

            using CosmosClient client = new(_databaseConfig.EndpointURI, _databaseConfig.PrimaryKey);

            //DB
            DatabaseResponse databaseResponse = await client.CreateDatabaseIfNotExistsAsync(_databaseConfig.DatabaseName);
            Database targetDatabase = databaseResponse.Database;

            //Container
            Container priceContainer = await targetDatabase.CreateContainerIfNotExistsAsync(_databaseConfig.PriceCollection, _databaseConfig.PricePartition);

            //read item to see if exist
            EnergyPrice testPrice = new();

            //COnvert date to strings
            string dateToCheckUTCstring = dateToCheckUTC.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss'Z'");

            testPrice.id = dateToCheckUTCstring;

            //see if price in DB for date-time
            try
            {
                ItemResponse<EnergyPrice> priceResponse = await priceContainer.ReadItemAsync<EnergyPrice>(testPrice.id, new PartitionKey(testPrice.id));
                //Found
                return priceResponse;
            }
            catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }
        }

        public async Task<EnergyPrice> GePriceItemLast()
        {
            using CosmosClient client = new(_databaseConfig.EndpointURI, _databaseConfig.PrimaryKey);

            //DB
            DatabaseResponse databaseResponse = await client.CreateDatabaseIfNotExistsAsync(_databaseConfig.DatabaseName);
            Database targetDatabase = databaseResponse.Database;

            //Container
            Container priceContainer = await targetDatabase.CreateContainerIfNotExistsAsync(_databaseConfig.PriceCollection, _databaseConfig.PricePartition);

            QueryDefinition singleQuery = new QueryDefinition("SELECT TOP 1 * FROM c ORDER BY c.id DESC");

            using FeedIterator<EnergyPrice> filteredFeed = priceContainer.GetItemQueryIterator<EnergyPrice>(singleQuery);

            FeedResponse<EnergyPrice> responseOne = await filteredFeed.ReadNextAsync();
            if (responseOne.StatusCode != HttpStatusCode.OK)
            {
                throw new Exception("GePriceItemLast DataStore call failed");
            }
            else
            {
                return responseOne.Resource.FirstOrDefault();
            }
        }

        public async Task<bool> SavePriceItems(UnitRates unitRates)
        {
            CheckConfig();

            //CosmoDB RU counters to avoid maxing it
            int costTotal = 0;
            DateTime? countTimer = null, startTimer = null;

            using CosmosClient client = new(_databaseConfig.EndpointURI, _databaseConfig.PrimaryKey);

            //DB
            DatabaseResponse databaseResponse = await client.CreateDatabaseIfNotExistsAsync(_databaseConfig.DatabaseName);
            Database targetDatabase = databaseResponse.Database;

            //Container
            Container priceContainer = await targetDatabase.CreateContainerIfNotExistsAsync(_databaseConfig.PriceCollection, _databaseConfig.PricePartition);

            //Db unit Prices
            if (startTimer == null)
            {
                startTimer = DateTime.Now;
            }

            foreach (EnergyPrice priceItem in unitRates.Results)
            {
                ItemResponse<EnergyPrice> unitPriceResponse = await priceContainer.UpsertItemAsync<EnergyPrice>(priceItem, new PartitionKey(priceItem.id));

                costTotal += (int)unitPriceResponse.RequestCharge;

                //sleep if 0.8sec and above DatabaseRUMax (400) RU cost
                countTimer = DateTime.Now;
                if (countTimer > startTimer.Value.AddMilliseconds(800)
                    && costTotal > _databaseConfig.DatabaseRUMax)
                {
                    Thread.Sleep(400);
                    costTotal = 0;
                    startTimer = DateTime.Now;
                }

            }//EnergyPrice

            return true;
        }

        public async Task<List<Trigger>> GetHourlyTriggersSorted()
        {
            CheckConfig();

            List<Trigger> sortedTriggerList = [];

            using (CosmosClient client = new(_databaseConfig.EndpointURI, _databaseConfig.PrimaryKey))
            {
                //DB
                DatabaseResponse databaseResponse = await client.CreateDatabaseIfNotExistsAsync(_databaseConfig.DatabaseName);
                Database targetDatabase = databaseResponse.Database;

                Container triggerContainer = await targetDatabase.CreateContainerIfNotExistsAsync(_databaseConfig.TriggerCollection, _databaseConfig.TriggerPartition);

                using FeedIterator<Trigger> triggerFeed = triggerContainer.GetItemQueryIterator<Trigger>(queryText: "select * from c WHERE c.Interval = 'Hourly' AND c.Active = true ");

                //triggerFeed.
                List<Trigger> triggers = [];
                while (triggerFeed.HasMoreResults)
                {
                    FeedResponse<Trigger> response = await triggerFeed.ReadNextAsync();
                    // Iterate query results
                    foreach (Trigger triggerItem in response)
                    {
                        triggers.Add(triggerItem);
                    }
                }

                //sort Trigger List
                sortedTriggerList = triggers.OrderBy(o => o.Order).ToList();
            }

            return sortedTriggerList;
        }

        public async Task<List<Trigger>> GetPerPriceTriggers(string mode)
        {
            CheckConfig();

            List<Trigger> sortedTriggerList = [];

            using (CosmosClient client = new(_databaseConfig.EndpointURI, _databaseConfig.PrimaryKey))
            {
                //DB
                DatabaseResponse databaseResponse = await client.CreateDatabaseIfNotExistsAsync(_databaseConfig.DatabaseName);
                Database targetDatabase = databaseResponse.Database;

                Container triggerContainer = await targetDatabase.CreateContainerIfNotExistsAsync(_databaseConfig.TriggerCollection, _databaseConfig.TriggerPartition);

                using FeedIterator<Trigger> triggerFeed = triggerContainer.GetItemQueryIterator<Trigger>(queryText: string.Format("select * from c WHERE c.Interval = 'PerPrice' AND ARRAY_CONTAINS(c.Modes,{{'Mode': '{0}', 'Active': true}}, true) ", mode));

                //triggerFeed.
                List<Trigger> triggers = [];

                while (triggerFeed.HasMoreResults)
                {
                    FeedResponse<Trigger> response = await triggerFeed.ReadNextAsync();

                    // Iterate query results
                    foreach (Trigger triggerItem in response)
                    {
                        triggers.Add(triggerItem);
                    }
                }

                sortedTriggerList = triggers.OrderBy(o => o.Order).ToList();

            }

            return sortedTriggerList;
        }

        public async Task<Trigger?> GetActiveMultiDayPerPriceTrigger()
        {
            CheckConfig();

            using (CosmosClient client = new(_databaseConfig.EndpointURI, _databaseConfig.PrimaryKey))
            {
                DatabaseResponse databaseResponse = await client.CreateDatabaseIfNotExistsAsync(_databaseConfig.DatabaseName);
                Database targetDatabase = databaseResponse.Database;
                Container triggerContainer = await targetDatabase.CreateContainerIfNotExistsAsync(_databaseConfig.TriggerCollection, _databaseConfig.TriggerPartition);

                QueryDefinition queryDefinition = new QueryDefinition(
                    "SELECT TOP 1 * FROM c WHERE c.Interval = @interval AND c.Type = @type AND c.Active = true")
                    .WithParameter("@interval", "PerPrice")
                    .WithParameter("@type", "SectionLow_Multi_Day");

                using FeedIterator<Trigger> triggerFeed = triggerContainer.GetItemQueryIterator<Trigger>(queryDefinition);
                if (!triggerFeed.HasMoreResults)
                {
                    return null;
                }

                FeedResponse<Trigger> response = await triggerFeed.ReadNextAsync();
                return response.Resource.FirstOrDefault();
            }
        }

        public async Task<List<EnergyPrice>> GetDateSpanPrices(DateTime dateFrom, DateTime dateTo)
        {
            List<EnergyPrice> energyPrices = [];

            using (CosmosClient client = new(_databaseConfig.EndpointURI, _databaseConfig.PrimaryKey))
            {
                //DB
                DatabaseResponse databaseResponse = await client.CreateDatabaseIfNotExistsAsync(_databaseConfig.DatabaseName);
                Database targetDatabase = databaseResponse.Database;

                //Container
                Container priceContainer = await targetDatabase.CreateContainerIfNotExistsAsync(_databaseConfig.PriceCollection, _databaseConfig.PricePartition);

                QueryDefinition queryDefinition = new QueryDefinition(
                    "select * from c where c.id >= @dateFrom and c.ValidTo <= @dateTo ")
                        .WithParameter("@dateFrom", dateFrom)
                        .WithParameter("@dateTo", dateTo);

                FeedIterator<EnergyPrice> queryResultSetIterator = priceContainer.GetItemQueryIterator<EnergyPrice>(queryDefinition);

                FeedResponse<EnergyPrice> currentResultSet = await queryResultSetIterator.ReadNextAsync();

                //Sort
                energyPrices = currentResultSet.OrderBy(p => p.id).ToList();
            }

            return energyPrices;
        }

        public async Task<List<ActionGroup>> GetActionGroups(List<string> actionGroupIDs)
        {
            //simpler to get all action groups then filter to those in actionGroupIDs

            List<ActionGroup> actionGroups = [];

            using (CosmosClient client = new(_databaseConfig.EndpointURI, _databaseConfig.PrimaryKey))
            {
                //DB
                DatabaseResponse databaseResponse = await client.CreateDatabaseIfNotExistsAsync(_databaseConfig.DatabaseName);
                Database targetDatabase = databaseResponse.Database;

                //Container
                Container actionGroupContainer = await targetDatabase.CreateContainerIfNotExistsAsync(_databaseConfig.ActionGroupCollection, _databaseConfig.ActionGroupPartition);
                //list of Tuples
                List<(string, PartitionKey)> itemsToFind = [];

                foreach (string groupID in actionGroupIDs)
                {
                    itemsToFind.Add((groupID, new PartitionKey(groupID)));
                }

                //Fetch multiple
                FeedResponse<ActionGroup> feedResponse = await actionGroupContainer.ReadManyItemsAsync<ActionGroup>(
                    items: itemsToFind
                );

                actionGroups = feedResponse.ToList();
            }

            return actionGroups;
        }

        public async Task<ActionGroup> GetActionGroup(string actionGroupID)
        {
            ItemResponse<ActionGroup> actionGroup;

            using CosmosClient client = new(_databaseConfig.EndpointURI, _databaseConfig.PrimaryKey);
            //DB
            DatabaseResponse databaseResponse = await client.CreateDatabaseIfNotExistsAsync(_databaseConfig.DatabaseName);
            Database targetDatabase = databaseResponse.Database;

            //Container
            Container actionGroupContainer = await targetDatabase.CreateContainerIfNotExistsAsync(_databaseConfig.ActionGroupCollection, _databaseConfig.ActionGroupPartition);
            PartitionKey partitionKey = new(_databaseConfig.ActionGroupPartition);

            try
            {
                actionGroup = await actionGroupContainer.ReadItemAsync<ActionGroup>(actionGroupID, new PartitionKey(actionGroupID));
                return actionGroup;
            }
            catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                //log later
                return null;
            }
        }

        public async Task SaveActionGroup(ActionGroup actionGroup)
        {
            using CosmosClient client = new(_databaseConfig.EndpointURI, _databaseConfig.PrimaryKey);
            //DB
            DatabaseResponse databaseResponse = await client.CreateDatabaseIfNotExistsAsync(_databaseConfig.DatabaseName);
            Database targetDatabase = databaseResponse.Database;

            //Container
            Container actionGroupContainer = await targetDatabase.CreateContainerIfNotExistsAsync(_databaseConfig.ActionGroupCollection, _databaseConfig.ActionGroupPartition);
            PartitionKey partitionKey = new(_databaseConfig.ActionGroupPartition);

            //Upsert - Insert or Update
            //to cater for plug systems that can't refresh auth token - need to do full authentication.
            ItemResponse<ActionGroup> item = await actionGroupContainer.UpsertItemAsync<ActionGroup>(actionGroup, new PartitionKey(actionGroup.id));

        }

        public async Task SetActionGroupToken(string actionGroupID, string newToken)
        {
            using CosmosClient client = new(_databaseConfig.EndpointURI, _databaseConfig.PrimaryKey);

            //DB
            DatabaseResponse databaseResponse = await client.CreateDatabaseIfNotExistsAsync(_databaseConfig.DatabaseName);
            Database targetDatabase = databaseResponse.Database;

            //Container
            Container actionGroupContainer = await targetDatabase.CreateContainerIfNotExistsAsync(_databaseConfig.ActionGroupCollection, _databaseConfig.ActionGroupPartition);
            PartitionKey partitionKey = new(_databaseConfig.ActionGroupPartition);

            //Update ActionGroup
            List<PatchOperation> operations =
             [
                PatchOperation.Replace("/Token", newToken),
                PatchOperation.Replace("/LastUpdated", DateTime.Now)
             ];

            ItemResponse<ActionGroup> responseUpdate = await actionGroupContainer.PatchItemAsync<ActionGroup>(
                id: actionGroupID,
                new PartitionKey(actionGroupID),
                patchOperations: operations
            );

        }

        internal void CheckConfig()
        {
            if (_databaseConfig == null)
            {
                throw new ArgumentNullException("_databaseCOnfig is null in CosmosDBDataStore");
            }
        }

        public async Task OverrideInsertUpdate(OverrideTrigger overrideItem)
        {
            using CosmosClient client = new(_databaseConfig.EndpointURI, _databaseConfig.PrimaryKey);

            //DB
            DatabaseResponse databaseResponse = await client.CreateDatabaseIfNotExistsAsync(_databaseConfig.DatabaseName);
            Database targetDatabase = databaseResponse.Database;

            //Container
            Container overrideContainer = await targetDatabase.CreateContainerIfNotExistsAsync(_databaseConfig.OverrideCollection, _databaseConfig.OverridePartition);

            ItemResponse<OverrideTrigger> item = await overrideContainer.UpsertItemAsync<OverrideTrigger>(overrideItem, new PartitionKey(overrideItem.id));
        }

        public async Task<OverrideTrigger> GetOverride(string idStartDate)
        {
            using CosmosClient client = new(_databaseConfig.EndpointURI, _databaseConfig.PrimaryKey);

            //DB
            DatabaseResponse databaseResponse = await client.CreateDatabaseIfNotExistsAsync(_databaseConfig.DatabaseName);
            Database targetDatabase = databaseResponse.Database;

            //Container
            Container overrideContainer = await targetDatabase.CreateContainerIfNotExistsAsync(_databaseConfig.OverrideCollection, _databaseConfig.OverridePartition);

            OverrideTrigger overrideItem = new();

            try
            {
                var parameterizedQuery = new QueryDefinition(query: "SELECT * FROM ot WHERE ot.id <= @currentDateTimeUTC AND ot.EndDate >= @currentDateTimeUTC")
                .WithParameter("@currentDateTimeUTC", idStartDate);

                //overrideItem = await overrideContainer.ReadItemAsync<OverrideTrigger>(idStartDate, new PartitionKey(idStartDate));
                using FeedIterator<OverrideTrigger> filteredFeed = overrideContainer.GetItemQueryIterator<OverrideTrigger>(
                    queryDefinition: parameterizedQuery
                );

                FeedResponse<OverrideTrigger> responseOne = await filteredFeed.ReadNextAsync();
                if (responseOne.StatusCode != HttpStatusCode.OK)
                {
                    //tnot log here
                    throw new Exception("OverrideTrigger DataStore call failed");
                }
                else
                {
                    return responseOne.Resource.FirstOrDefault();
                }

            }
            catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                //no error log - might not exist
                return null;
            }

        }

        public async Task<DBConfigString> GetConfigString(string configName)
        {
            CheckConfig();

            using (CosmosClient client = new(_databaseConfig.EndpointURI, _databaseConfig.PrimaryKey))
            {
                DatabaseResponse databaseResponse = await client.CreateDatabaseIfNotExistsAsync(_databaseConfig.DatabaseName);
                Database targetDatabase = databaseResponse.Database;

                Container configContainer = await targetDatabase.CreateContainerIfNotExistsAsync(_databaseConfig.ConfigCollection, _databaseConfig.ConfigPartition);

                DBConfigString dbconfigString = new();

                try
                {
                    var parameterizedQuery = new QueryDefinition(query: "SELECT * FROM cfg WHERE cfg.id = @configName")
                    .WithParameter("@configName", configName);

                    //overrideItem = await overrideContainer.ReadItemAsync<OverrideTrigger>(idStartDate, new PartitionKey(idStartDate));
                    using FeedIterator<DBConfigString> filteredFeed = configContainer.GetItemQueryIterator<DBConfigString>(
                        queryDefinition: parameterizedQuery
                    );

                    FeedResponse<DBConfigString> responseOne = await filteredFeed.ReadNextAsync();
                    if (responseOne.StatusCode != HttpStatusCode.OK)
                    {
                        //not log here
                        throw new Exception("Config DataStore call failed");
                    }
                    else
                    {
                        return responseOne.Resource.FirstOrDefault();
                    }

                }
                catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
                {
                    //no error log - might not exist
                    return null;
                }
            }

        }

        public async Task SetConfigString(DBConfigString configString)
        {
            CheckConfig();

            using CosmosClient client = new(_databaseConfig.EndpointURI, _databaseConfig.PrimaryKey);

            //DB
            DatabaseResponse databaseResponse = await client.CreateDatabaseIfNotExistsAsync(_databaseConfig.DatabaseName);
            Database targetDatabase = databaseResponse.Database;

            //Container
            Container configContainer = await targetDatabase.CreateContainerIfNotExistsAsync(_databaseConfig.ConfigCollection, _databaseConfig.ConfigPartition);

            PartitionKey partitionKey = new(_databaseConfig.ConfigPartition);

            //Update ActionGroup
            List<PatchOperation> operations =
             [
                PatchOperation.Replace("/Value", configString.Value)
             ];

            ItemResponse<ActionGroup> responseUpdate = await configContainer.PatchItemAsync<ActionGroup>(
                id: configString.id,
                new PartitionKey(configString.id),
                patchOperations: operations
            );

            return;
        }

        public async Task<bool> SaveDailyLowest(LowestDailySection lowestDaily)
        {
            CheckConfig();

            using CosmosClient client = new(_databaseConfig.EndpointURI, _databaseConfig.PrimaryKey);

            //DB
            DatabaseResponse databaseResponse = await client.CreateDatabaseIfNotExistsAsync(_databaseConfig.DatabaseName);
            Database targetDatabase = databaseResponse.Database;

            //Container
            Container lowestDailyContainer = await targetDatabase.CreateContainerIfNotExistsAsync(_databaseConfig.LowestDailyCollection, _databaseConfig.LowestDailyPartition);

            ItemResponse<LowestDailySection> lowestDaySectionResponse = await lowestDailyContainer.UpsertItemAsync<LowestDailySection>(lowestDaily, new PartitionKey(lowestDaily.id));

            if (lowestDaySectionResponse.StatusCode != HttpStatusCode.OK)
            {
                return false;
            }

            return true;
        }

        public async Task<LowestDailySection> GetDailyLowestForPeriod(int noDaysBack)
        {
            DateTime fromDate = DateTime.Now.AddDays(- noDaysBack);

            DateTime dateTimeFrom = new DateTime(
                            fromDate.Year,
                            fromDate.Month,
                            fromDate.Day,
                            00, 00, 00);

            DateTime dateTimeTo = new DateTime(
                                        DateTime.Now.Year,
                                        DateTime.Now.Month,
                                        DateTime.Now.Day,
                                        23, 59, 59);

            using (CosmosClient client = new(_databaseConfig.EndpointURI, _databaseConfig.PrimaryKey))
            {
                //DB
                DatabaseResponse databaseResponse = await client.CreateDatabaseIfNotExistsAsync(_databaseConfig.DatabaseName);
                Database targetDatabase = databaseResponse.Database;

                //Container
                Container dailyLowestContainer = await targetDatabase.CreateContainerIfNotExistsAsync(_databaseConfig.LowestDailyCollection, _databaseConfig.LowestDailyPartition);

                QueryDefinition queryDefinition = new QueryDefinition(
                                """
                                SELECT TOP 1 *
                                FROM c 
                                WHERE  c.id >= @dateFrom and c.id <= @dateTo
                                ORDER BY c.AvgValueIncVat ASC
                                """)
                                    .WithParameter("@dateFrom", dateTimeFrom)
                                    .WithParameter("@dateTo", dateTimeTo);

                using FeedIterator<LowestDailySection> filteredFeed = dailyLowestContainer.GetItemQueryIterator<LowestDailySection>(queryDefinition);

                FeedResponse<LowestDailySection> responseOne = await filteredFeed.ReadNextAsync();
                if (responseOne.StatusCode != HttpStatusCode.OK)
                {
                    throw new Exception("GetDailyLowestForPeriod DataStore call failed");
                }
                else
                {
                    return responseOne.Resource.FirstOrDefault();
                }

            }
        }
    }
}