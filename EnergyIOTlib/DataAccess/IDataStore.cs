using EnergyIOT.Models;

namespace EnergyIOT.DataAccess
{
    public interface IDataStore
    {
        void Config(DatabaseConfig dbConfig);
        Task<EnergyPrice> GetPriceItemByDate(DateTime dateToCheckUTC);
        Task<EnergyPrice> GePriceItemLast();
        Task<bool> SavePriceItems(UnitRates unitRates);
        Task<List<Trigger>> GetPerPriceTriggers(string mode);
        Task<Trigger?> GetActiveMultiDayPerPriceTrigger();
        Task<List<Trigger>> GetHourlyTriggersSorted();
        Task<List<EnergyPrice>> GetDateSpanPrices(DateTime dateFrom, DateTime dateTo);
        Task<List<ActionGroup>> GetActionGroups(List<string> actionGroupIDs);
        Task<ActionGroup> GetActionGroup(string actionGroupID);
        Task SaveActionGroup(ActionGroup actionGroup);
        Task SetActionGroupToken(string actionGroupID, string token);
        Task OverrideInsertUpdate(OverrideTrigger overrideItem);
        Task<OverrideTrigger> GetOverride(string idStartDate);
        Task<DBConfigString> GetConfigString(string configName);
        Task SetConfigString(DBConfigString configString);
        Task<bool> SaveDailyLowest(LowestDailySection lowestDaily);
        Task<LowestDailySection> GetDailyLowestForPeriod(Int32 noDaysBack);
    }
}