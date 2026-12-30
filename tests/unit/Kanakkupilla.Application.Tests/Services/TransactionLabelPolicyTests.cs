using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class TransactionLabelPolicyTests
{
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("school|fees")]
    [InlineData("school\nfees")]
    [InlineData("school\tfees")]
    [InlineData("school\u007ffees")]
    [InlineData("123456789012345678901234567890123456789012345678901")]
    public async Task InvalidCanonicalLabelsAreRejectedBeforePersistence(string label)
    {
        var data = new LabelData();
        await Assert.ThrowsAsync<ArgumentException>(() => data.Service.AddAsync(data.Account.Id, 100m,
            TransactionType.Expense, "education", new(2026, 8, 2), tagNames: [label]));
        Assert.Empty(data.Tags);
        Assert.Empty(data.Transactions);
    }

    [Fact]
    public async Task CanonicalLabelsTrimDeduplicateAndPreserveIndicText()
    {
        var data = new LabelData();
        await data.Service.AddAsync(data.Account.Id, 100m, TransactionType.Expense, "education", new(2026, 8, 2),
            tagNames: [" School ", "school", " പഠനം "]);
        Assert.Equal(["School", "പഠനം"], data.Tags.Select(tag => tag.Name));
        Assert.Equal(2, Assert.Single(data.Transactions).TransactionTags.Count);
    }

    private sealed class LabelData
    {
        public Account Account { get; } = new() { Id = Guid.NewGuid(), UserId = Guid.NewGuid() };
        public List<Tag> Tags { get; } = [];
        public List<Transaction> Transactions { get; } = [];
        public TransactionService Service { get; }
        public LabelData()
        {
            Service = new(ServiceTestDoubles.Proxy<ITransactionRepository>((method, args) => method == "AddAsync"
                    ? AddTransaction((Transaction)args[0]!) : throw new NotSupportedException(method)),
                ServiceTestDoubles.Proxy<IAccountRepository>((method, _) => method == "GetByIdAsync"
                    ? Task.FromResult<Account?>(Account) : throw new NotSupportedException(method)),
                ServiceTestDoubles.Proxy<ITagRepository>((method, args) => method switch
                {
                    "GetByNameAsync" => Task.FromResult(Tags.FirstOrDefault(tag => tag.Name.Equals((string)args[0]!, StringComparison.OrdinalIgnoreCase))),
                    "AddAsync" => AddTag((Tag)args[0]!),
                    _ => throw new NotSupportedException(method),
                }), new ServiceTestDoubles.User(Account.UserId), new ServiceTestDoubles.UnitOfWork(), new ServiceTestDoubles.Clock());
        }
        private Task AddTag(Tag item) { Tags.Add(item); return Task.CompletedTask; }
        private Task AddTransaction(Transaction item) { Transactions.Add(item); return Task.CompletedTask; }
    }
}
