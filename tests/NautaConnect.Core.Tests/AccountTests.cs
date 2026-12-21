using System.Linq;
using NautaConnect.Core;
using Xunit;

namespace NautaConnect.Core.Tests;

public class AccountTests
{
    private static SessionStore NewStore(out InMemoryKeyValueStore backing)
    {
        backing = new InMemoryKeyValueStore();
        return new SessionStore(backing);
    }

    [Fact]
    public void StartsWithNoAccounts()
    {
        SessionStore store = NewStore(out _);
        Assert.Empty(store.Accounts);
        Assert.Equal(string.Empty, store.Username);
    }

    [Fact]
    public void AddsAccountsInOrderAndSelectsTheFirstOne()
    {
        SessionStore store = NewStore(out _);
        Assert.True(store.AddAccount("ana@nauta.com.cu"));
        Assert.True(store.AddAccount("  luis@nauta.co.cu "));

        Assert.Equal(new[] { "ana@nauta.com.cu", "luis@nauta.co.cu" }, store.Accounts.ToArray());
        Assert.Equal("ana@nauta.com.cu", store.Username);
    }

    [Fact]
    public void RejectsDuplicatesIgnoringCaseAndInvalidNames()
    {
        SessionStore store = NewStore(out _);
        Assert.True(store.AddAccount("ana@nauta.com.cu"));

        Assert.False(store.AddAccount("ANA@nauta.com.cu"));
        Assert.False(store.AddAccount(""));
        Assert.False(store.AddAccount("   "));
        Assert.False(store.AddAccount("two words@nauta.com.cu"));
        Assert.False(store.AddAccount("line\nbreak@nauta.com.cu"));
        Assert.Single(store.Accounts);
    }

    [Fact]
    public void SelectingASavedAccountChangesTheOneUsedToConnect()
    {
        SessionStore store = NewStore(out _);
        store.AddAccount("ana@nauta.com.cu");
        store.AddAccount("luis@nauta.co.cu");

        Assert.True(store.SelectAccount("LUIS@nauta.co.cu"));
        Assert.Equal("luis@nauta.co.cu", store.Username);

        Assert.False(store.SelectAccount("nobody@nauta.com.cu"));
        Assert.Equal("luis@nauta.co.cu", store.Username);
    }

    [Fact]
    public void RemovingTheSelectedAccountSelectsTheFirstRemaining()
    {
        SessionStore store = NewStore(out _);
        store.AddAccount("ana@nauta.com.cu");
        store.AddAccount("luis@nauta.co.cu");
        store.SelectAccount("luis@nauta.co.cu");

        Assert.True(store.RemoveAccount("luis@nauta.co.cu"));
        Assert.Equal(new[] { "ana@nauta.com.cu" }, store.Accounts.ToArray());
        Assert.Equal("ana@nauta.com.cu", store.Username);

        Assert.True(store.RemoveAccount("ana@nauta.com.cu"));
        Assert.Empty(store.Accounts);
        Assert.Equal(string.Empty, store.Username);

        Assert.False(store.RemoveAccount("ana@nauta.com.cu"));
    }

    [Fact]
    public void RemovingAnotherAccountKeepsTheSelection()
    {
        SessionStore store = NewStore(out _);
        store.AddAccount("ana@nauta.com.cu");
        store.AddAccount("luis@nauta.co.cu");
        store.SelectAccount("luis@nauta.co.cu");

        Assert.True(store.RemoveAccount("ana@nauta.com.cu"));
        Assert.Equal("luis@nauta.co.cu", store.Username);
    }

    [Fact]
    public void SingleAccountFromAnOlderVersionBecomesTheAccountList()
    {
        SessionStore store = NewStore(out InMemoryKeyValueStore backing);
        backing.SetString("username", "ana@nauta.com.cu");

        Assert.Equal(new[] { "ana@nauta.com.cu" }, store.Accounts.ToArray());
        Assert.Equal("ana@nauta.com.cu", store.Username);

        Assert.True(store.AddAccount("luis@nauta.co.cu"));
        Assert.Equal(new[] { "ana@nauta.com.cu", "luis@nauta.co.cu" }, store.Accounts.ToArray());
        Assert.Equal("ana@nauta.com.cu", store.Username);
    }

    [Fact]
    public void RemovedLastAccountDoesNotComeBackFromTheOldSetting()
    {
        SessionStore store = NewStore(out InMemoryKeyValueStore backing);
        backing.SetString("username", "ana@nauta.com.cu");

        Assert.True(store.RemoveAccount("ana@nauta.com.cu"));
        Assert.Empty(new SessionStore(backing).Accounts);
    }

    [Fact]
    public void SettingUsernameStillWorksAndSavesTheAccount()
    {
        SessionStore store = NewStore(out _);
        store.Username = "ana@nauta.com.cu";

        Assert.Equal("ana@nauta.com.cu", store.Username);
        Assert.Equal(new[] { "ana@nauta.com.cu" }, store.Accounts.ToArray());
    }

    [Fact]
    public void AccountListNeverHoldsAPassword()
    {
        SessionStore store = NewStore(out InMemoryKeyValueStore backing);
        store.AddAccount("ana@nauta.com.cu");

        Assert.Equal("ana@nauta.com.cu", backing.GetString("accounts"));
        Assert.Equal("ana@nauta.com.cu", backing.GetString("username"));
    }
}
