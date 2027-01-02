// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Configuration;
using ClassicUO.Game.Managers;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers
{
    public class AuraManagerTests
    {
        private const ushort RED = 0x0023;

        [Fact]
        public void OutlinesGoByNotorietyAndThePlayersOwnAlwaysDoes()
        {
            var profile = new Profile { PartyAura = false, PartyAuraHue = 0x0123 };

            AuraManager.HueOf(own: false, inParty: false, RED, profile).Should().Be(RED);
            AuraManager.HueOf(own: true, inParty: false, RED, profile).Should().Be(RED);
            AuraManager.HueOf(own: false, inParty: true, RED, profile).Should().Be(RED, "the party has no colour of its own");
            AuraManager.HueOf(own: false, inParty: false, 0, profile).Should().NotBe(0, "hue 0 is no colour");

            profile.PartyAura = true;
            AuraManager.HueOf(own: false, inParty: true, RED, profile).Should().Be(0x0123);
            AuraManager.HueOf(own: true, inParty: true, RED, profile).Should().Be(RED);
        }
    }
}
