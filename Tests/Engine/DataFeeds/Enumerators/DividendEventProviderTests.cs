/*
* QUANTCONNECT.COM - Democratizing Finance, Empowering Individuals.
* Lean Algorithmic Trading Engine v2.0. Copyright 2014 QuantConnect Corporation.
*
* Licensed under the Apache License, Version 2.0 (the "License");
* you may not use this file except in compliance with the License.
* You may obtain a copy of the License at http://www.apache.org/licenses/LICENSE-2.0
*
* Unless required by applicable law or agreed to in writing, software
* distributed under the License is distributed on an "AS IS" BASIS,
* WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
* See the License for the specific language governing permissions and
* limitations under the License.
*/

using System;
using System.Linq;
using NUnit.Framework;
using QuantConnect.Data;
using System.Globalization;
using QuantConnect.Data.Market;
using QuantConnect.Data.Auxiliary;
using QuantConnect.Interfaces;
using QuantConnect.Lean.Engine.DataFeeds.Enumerators;

namespace QuantConnect.Tests.Engine.DataFeeds.Enumerators
{
    [TestFixture]
    public class DividendEventProviderTests
    {
        // From https://www.nasdaq.com/market-activity/stocks/aapl/dividend-history
        [TestCase("20121106", 2.65)]
        [TestCase("20130206", 2.65)]
        [TestCase("20130508", 3.05)]
        [TestCase("20130807", 3.05)]
        [TestCase("20131105", 3.05)]
        [TestCase("20140205", 3.05)]
        [TestCase("20140507", 3.29)]
        [TestCase("20140806", 0.47)]
        [TestCase("20141105", 0.47)]
        [TestCase("20150204", 0.47)]
        [TestCase("20150506", 0.52)]
        [TestCase("20150805", 0.52)]
        [TestCase("20151104", 0.52)]
        [TestCase("20160203", 0.52)]
        [TestCase("20160504", 0.57)]
        [TestCase("20160803", 0.57)]
        [TestCase("20161102", 0.57)]
        [TestCase("20170208", 0.57)]
        [TestCase("20170510", 0.63)]
        [TestCase("20170809", 0.63)]
        [TestCase("20171109", 0.63)]
        [TestCase("20180208", 0.63)]
        [TestCase("20180510", 0.73)]
        public void DividendsDistribution(string exDividendDateStr, decimal expectedDistribution)
        {
            var dividendProvider = new DividendEventProvider();
            var config = new SubscriptionDataConfig(typeof(TradeBar), Symbols.AAPL, Resolution.Second, TimeZones.NewYork, TimeZones.NewYork,
                false, false, false);

            var start = new DateTime(1998, 01, 02);
            dividendProvider.Initialize(config, TestGlobals.FactorFileProvider, TestGlobals.MapFileProvider, start);

            var exDividendDate = DateTime.ParseExact(exDividendDateStr, DateFormat.EightCharacter, CultureInfo.InvariantCulture);

            var events = dividendProvider
                .GetEvents(new NewTradableDateEventArgs(exDividendDate, null, Symbols.AAPL, null))
                .ToList();
            // ex dividend date does not emit anything
            Assert.AreEqual(0, events.Count);

            events = dividendProvider
                .GetEvents(new NewTradableDateEventArgs(exDividendDate.AddDays(1), null, Symbols.AAPL, null))
                .ToList();

            Assert.AreEqual(1, events.Count);
            var dividend = events[0] as Dividend;
            Assert.IsNotNull(dividend);

            Assert.AreEqual(expectedDistribution, dividend.Distribution);
        }

        [TestCase(DataNormalizationMode.TotalReturn, false, 0.2, 10.2)]
        [TestCase(DataNormalizationMode.TotalReturn, true, 0.2, 10.2)]
        [TestCase(DataNormalizationMode.Raw, true, 2, 8)]
        [TestCase(DataNormalizationMode.Adjusted, true, 2, 8)]
        [TestCase(DataNormalizationMode.SplitAdjusted, true, 2, 8)]
        public void DividendsAcrossSplit(DataNormalizationMode mode, bool splitOnMonday,
            decimal expectedFirstDividendSum, decimal expectedFinalPrice)
        {
            var friday = new DateTime(2018, 6, 1);
            var monday = friday.AddDays(3);
            var tuesday = monday.AddDays(1);
            var wednesday = tuesday.AddDays(1);

            // Both cash dividends are $2. The 10-for-1 split takes effect on Monday or Tuesday.
            var factors = new CorporateFactorProvider("AAPL", new[]
            {
                new CorporateFactorRow(friday, 0.98m * 0.8m, 0.1m, 100m),
                new CorporateFactorRow(monday, 0.8m, splitOnMonday ? 1m : 0.1m, splitOnMonday ? 9.8m : 98m),
                new CorporateFactorRow(tuesday, 0.8m, 1m, 10m),
                new CorporateFactorRow(wednesday, 1m, 1m, 8m)
            });
            var config = new SubscriptionDataConfig(typeof(TradeBar), Symbols.AAPL, Resolution.Daily, TimeZones.NewYork,
                TimeZones.NewYork, false, false, false, dataNormalizationMode: mode);
            var provider = new DividendEventProvider();
            provider.Initialize(config, new TestFactorFileProvider { FactorFile = factors }, TestGlobals.MapFileProvider, friday);

            Dividend[] DividendsOn(DateTime date) =>
                provider.GetEvents(new NewTradableDateEventArgs(date, null, Symbols.AAPL, null)).Cast<Dividend>().ToArray();

            Assert.IsEmpty(DividendsOn(friday));
            Assert.AreEqual(2m, DividendsOn(monday).Single().Distribution);
            Assert.AreEqual(expectedFirstDividendSum, config.SumOfDividends);
            Assert.IsEmpty(DividendsOn(tuesday));
            Assert.AreEqual(2m, DividendsOn(wednesday).Single().Distribution);
            Assert.AreEqual(expectedFirstDividendSum + 2m, config.SumOfDividends);

            var bar = new TradeBar(wednesday, Symbols.AAPL, 8m, 8m, 8m, 8m, 100m);
            Assert.AreEqual(expectedFinalPrice, bar.Normalize(factors.GetPriceFactor(wednesday, mode), mode, config.SumOfDividends).Price);
        }

        [Test]
        public void ThrowsWhenEmptyReferencePrice()
        {
            var dividendProvider = new DividendEventProvider();
            var config = new SubscriptionDataConfig(typeof(TradeBar), Symbols.AAPL, Resolution.Second, TimeZones.NewYork, TimeZones.NewYork,
                false, false, false);
            var start = new DateTime(1998, 01, 02);
            var row1 = new DateTime(2000, 01, 02);
            var row2 = new DateTime(2001, 01, 02);
            var row3 = new DateTime(2002, 01, 02);

            var factorFileProvider = new TestFactorFileProvider
            {
                FactorFile = new CorporateFactorProvider("AAPL", new []
                {
                    new CorporateFactorRow(row1, 0.693m, 1),
                    new CorporateFactorRow(row2, 0.77m, 1),
                    new CorporateFactorRow(row3, 0.85555m, 1)
                }, start)
            };

            dividendProvider.Initialize(config, factorFileProvider, TestGlobals.MapFileProvider, start);

            foreach (var row in factorFileProvider.FactorFile.Take(1))
            {
                var lastRawPrice = 100;
                var events = dividendProvider
                    .GetEvents(new NewTradableDateEventArgs(row.Date, null, Symbols.AAPL, lastRawPrice))
                    .ToList();
                // ex dividend date does not emit anything
                Assert.AreEqual(0, events.Count);

                Assert.Throws<InvalidOperationException>(() =>
                {
                    dividendProvider
                        .GetEvents(new NewTradableDateEventArgs(row.Date.AddDays(1), null, Symbols.AAPL, lastRawPrice))
                        .ToList();
                });
            }
        }

        private class TestFactorFileProvider : IFactorFileProvider
        {
            public CorporateFactorProvider FactorFile { get; set; }
            public void Initialize(IMapFileProvider mapFileProvider, IDataProvider dataProvider)
            {
            }

            public IFactorProvider Get(Symbol symbol)
            {
                return FactorFile;
            }
        }
    }
}
