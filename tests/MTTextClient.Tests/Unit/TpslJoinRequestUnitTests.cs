using System;
using System.Collections.Generic;
using FluentAssertions;
using MTShared.Network;
using MTShared.Types;
using MTTextClient.Core;
using Xunit;

namespace MTTextClient.Tests.Unit;

/// <summary>
/// TPSL JOIN request stamping. Live 2026-12-14 (binance-server): the join list
/// went out with its list-level requestExchangeType unset and the core dropped it
/// silently (no ack, book unchanged) while orders_join on the same parts applied.
/// </summary>
public sealed class TpslJoinRequestUnitTests
{
    private static TPSLInfoListData Stubs(params Int64[] ids)
    {
        TPSLInfoListData list = new TPSLInfoListData();
        list.infoData = new List<TPSLInfoData>();
        foreach (Int64 id in ids)
        {
            list.infoData.Add(new TPSLInfoData { id = id });
        }
        return list;
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void The_list_carries_the_profile_exchange()
    {
        TPSLInfoListData list = Stubs(1, 2);

        CoreConnection.PrepareJoinRequest(list, ExchangeType.BINANCE, _ => null);

        list.requestExchangeType.Should().Be(ExchangeType.BINANCE);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Cached_records_replace_the_id_stubs_and_carry_the_exchange()
    {
        TPSLInfoListData list = Stubs(10, 11);
        Dictionary<Int64, TPSLInfoData> cache = new Dictionary<Int64, TPSLInfoData>
        {
            [10] = new TPSLInfoData { id = 10, symbol = "btwusdt" },
            [11] = new TPSLInfoData { id = 11, symbol = "btwusdt" },
        };

        CoreConnection.PrepareJoinRequest(list, ExchangeType.BYBIT,
            id => cache.TryGetValue(id, out TPSLInfoData? hit) ? hit : null);

        list.requestExchangeType.Should().Be(ExchangeType.BYBIT);
        list.infoData.Should().HaveCount(2);
        list.infoData[0].Should().BeSameAs(cache[10]);
        list.infoData[1].Should().BeSameAs(cache[11]);
        list.infoData.Should().OnlyContain(e => e.requestExchangeType == ExchangeType.BYBIT);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void An_uncached_id_keeps_its_stub_but_still_gets_the_exchange()
    {
        TPSLInfoListData list = Stubs(20);

        CoreConnection.PrepareJoinRequest(list, ExchangeType.OKX, _ => null);

        list.infoData[0].id.Should().Be(20);
        list.infoData[0].requestExchangeType.Should().Be(ExchangeType.OKX);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void A_null_entry_list_still_stamps_the_list()
    {
        TPSLInfoListData list = new TPSLInfoListData();
        list.infoData = null;

        Action act = () => CoreConnection.PrepareJoinRequest(list, ExchangeType.BINANCE, _ => null);

        act.Should().NotThrow();
        list.requestExchangeType.Should().Be(ExchangeType.BINANCE);
    }
}
