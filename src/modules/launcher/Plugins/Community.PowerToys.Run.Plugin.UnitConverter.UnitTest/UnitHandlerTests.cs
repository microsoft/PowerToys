// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Wox.Plugin;

namespace Community.PowerToys.Run.Plugin.UnitConverter.UnitTest
{
    [TestClass]
    public class UnitHandlerTests
    {
        [TestMethod]
        public void HandleTemperature()
        {
            var convertModel = new ConvertModel(1, "DegreeCelsius", "DegreeFahrenheit");
            double result = UnitHandler.ConvertInput(convertModel, UnitsNet.Temperature.Info);
            Assert.AreEqual(33.79999999999999d, result);
        }

        [TestMethod]
        public void HandleLength()
        {
            var convertModel = new ConvertModel(1, "meter", "centimeter");
            double result = UnitHandler.ConvertInput(convertModel, UnitsNet.Length.Info);
            Assert.AreEqual(100, result);
        }

        [TestMethod]
        public void HandleNanometerToKilometer()
        {
            var convertModel = new ConvertModel(1, "nanometer", "kilometer");
            double result = UnitHandler.ConvertInput(convertModel, UnitsNet.Length.Info);
            Assert.AreEqual(1E-12, result);
        }

        [TestMethod]
        public void HandlePlurals()
        {
            var convertModel = new ConvertModel(1, "meters", "centimeters");
            double result = UnitHandler.ConvertInput(convertModel, UnitsNet.Length.Info);
            Assert.AreEqual(100, result);
        }

        [TestMethod]
        public void HandlesByteCapitals()
        {
            var convertModel = new ConvertModel(1, "kB", "kb");
            double result = UnitHandler.ConvertInput(convertModel, UnitsNet.Information.Info);
            Assert.AreEqual(8, result);
        }

        [TestMethod]
        public void HandlesParsecToNanometer()
        {
            var convertModel = new ConvertModel(1, "parsec", "nanometer");
            var result = UnitHandler.Convert(convertModel).Single();
            var str = result.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Assert.AreEqual(3.08567758128E+25, result.ConvertedValue);
            Assert.AreEqual("3.08567758128E+25 nanometer", str);
        }

        [TestMethod]
        public void HandlesNanometerToParsec()
        {
            var convertModel = new ConvertModel(1, "nanometer", "parsec");
            var result = UnitHandler.Convert(convertModel).Single();
            var str = result.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Assert.AreEqual(3.240779289666357E-26, result.ConvertedValue);
            Assert.AreEqual("3.2407792896664E-26 parsec", str);
        }

        [TestMethod]
        [DataRow("16 oz to kg", "en-US", "Mass", 0.45359237, "kg")]
        [DataRow("16 ounce to kg", "en-US", "Mass", 0.45359237, "kg")]
        [DataRow("16 ounces to kg", "en-US", "Mass", 0.45359237, "kg")]
        [DataRow("16 oz to kg", "en-GB", "Mass", 0.45359237, "kg")]
        [DataRow("1 kg to oz", "en-US", "Mass", 35.27396195, "oz")]
        [DataRow("16 oz to liters", "en-US", "Volume", 0.473176473, "liters")]
        [DataRow("16 ounces to liters", "en-US", "Volume", 0.473176473, "liters")]
        [DataRow("16 ounces to liters", "en-GB", "Volume", 0.454609, "liters")]
        [DataRow("2 liters to ounces", "en-US", "Volume", 67.6280454, "UsOunce")]
        public void HandlesOuncesOfMassAndVolume(string query, string culture, string quantity, double expectedValue, string expectedUnit)
        {
            CultureInfo originalCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo(culture);
                var result = UnitHandler.Convert(InputInterpreter.Parse(new Query(query))).Single();
                Assert.AreEqual(quantity, result.QuantityInfo.Name);
                Assert.AreEqual(expectedValue, result.ConvertedValue, 1e-6);
                Assert.AreEqual(expectedUnit, result.UnitName);
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
            }
        }

        [TestMethod]
        public void HandleInvalidModel()
        {
            var convertModel = new ConvertModel(1, "aa", "bb");
            var results = UnitHandler.Convert(convertModel);
            Assert.AreEqual(0, results.Count());
        }

        [TestMethod]
        public void RoundNormalValue()
        {
            var convertModel = new ConvertModel(3.14159265358979323, "stone", "kg");
            var result = UnitHandler.Convert(convertModel).Single();
            var str = result.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Assert.AreEqual("19.950018128979… kg", str);
        }
    }
}
