// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using KeyboardManagerEditorUI.Interop;
using KeyboardManagerEditorUI.Pages;
using KeyboardManagerEditorUI.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    [TestClass]
    public class InteropAndStateTests
    {
        [TestMethod]
        public void KeyboardManagerInterop_AllBoolDllImportsAndStructFields_MustUseUnmanagedTypeI1()
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            MethodInfo[] dllImportMethods = typeof(KeyboardManagerInterop)
                .GetMethods(flags)
                .Where(m => m.GetCustomAttribute<DllImportAttribute>() is not null)
                .ToArray();

            Assert.IsTrue(dllImportMethods.Length > 0, "Expected DllImport methods on KeyboardManagerInterop.");

            foreach (MethodInfo method in dllImportMethods)
            {
                if (method.ReturnType == typeof(bool))
                {
                    MarshalAsAttribute? returnMarshal = method.ReturnParameter.GetCustomAttribute<MarshalAsAttribute>();
                    Assert.IsNotNull(returnMarshal, $"{method.Name} bool return value must declare [return: MarshalAs(UnmanagedType.I1)].");
                    Assert.AreEqual(UnmanagedType.I1, returnMarshal.Value, $"{method.Name} bool return value must use UnmanagedType.I1 to match C++ bool.");
                }

                foreach (ParameterInfo parameter in method.GetParameters())
                {
                    if (parameter.ParameterType == typeof(bool))
                    {
                        MarshalAsAttribute? paramMarshal = parameter.GetCustomAttribute<MarshalAsAttribute>();
                        Assert.IsNotNull(paramMarshal, $"{method.Name}({parameter.Name}) bool parameter must declare [MarshalAs(UnmanagedType.I1)].");
                        Assert.AreEqual(UnmanagedType.I1, paramMarshal.Value, $"{method.Name}({parameter.Name}) bool parameter must use UnmanagedType.I1.");
                    }
                }
            }

            Type[] interopStructs = typeof(KeyboardManagerInterop).Assembly
                .GetTypes()
                .Where(t => t.Namespace == typeof(KeyboardManagerInterop).Namespace && t.IsValueType && !t.IsEnum)
                .ToArray();

            Assert.IsTrue(interopStructs.Length > 0, "Expected interop structs in KeyboardManagerEditorUI.Interop.");

            foreach (Type structType in interopStructs)
            {
                foreach (FieldInfo field in structType.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                {
                    if (field.FieldType == typeof(bool))
                    {
                        MarshalAsAttribute? fieldMarshal = field.GetCustomAttribute<MarshalAsAttribute>();
                        Assert.IsNotNull(fieldMarshal, $"{structType.Name}.{field.Name} bool field must declare [MarshalAs(UnmanagedType.I1)].");
                        Assert.AreEqual(UnmanagedType.I1, fieldMarshal.Value, $"{structType.Name}.{field.Name} bool field must use UnmanagedType.I1.");
                    }
                }
            }
        }

        [TestMethod]
        [DataRow(false, false, false, "Error")]
        [DataRow(false, false, true, "Error")]
        [DataRow(false, true, false, "Error")]
        [DataRow(false, true, true, "Error")]
        [DataRow(true, false, false, "Empty")]
        [DataRow(true, false, true, "Empty")]
        [DataRow(true, true, false, "NoResults")]
        [DataRow(true, true, true, "HasMappings")]
        public void MainPage_ResolveMappingState_ShouldMatchTruthTable(
            bool hasMappingService,
            bool hasData,
            bool hasVisible,
            string expectedState)
        {
            Assert.AreEqual(expectedState, MainPage.ResolveMappingState(hasMappingService, hasData, hasVisible));
        }

        [TestMethod]
        public void SettingsManager_TryLoadAndCorrelate_ShouldRespectDisableInitializationSwitch()
        {
            Assert.IsFalse(SettingsManager.TryLoadAndCorrelate(out KeyboardMappingService? service, out Exception? error));
            Assert.IsNull(service);
            Assert.IsNull(error);
        }
    }
}
