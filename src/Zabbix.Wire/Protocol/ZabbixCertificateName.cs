// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.Collections.Frozen;
using System.Formats.Asn1;
using System.Globalization;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Community.Zabbix.Protocol;

/// <summary>
/// Renders a certificate's issuer or subject as Zabbix compares it: <c>X509_NAME_print_ex(…, XN_FLAG_RFC2253 &amp;
/// ~ASN1_STRFLGS_ESC_MSB)</c> (<c>zbx_x509_dn_gets</c>, <c>src/libs/zbxcomms/tls_openssl.c</c>), the string a
/// <c>TLSServerCertIssuer</c>/<c>TLSServerCertSubject</c> pin is <c>strcmp</c>ed against.
/// </summary>
/// <remarks>
/// RDNs most specific first, <c>,</c> between them and <c>+</c> inside one (both without spaces, a multi-valued RDN
/// reversed too), OpenSSL's short names, RFC 2253 backslash escapes, UTF-8 left as is, and an unnamed attribute printed
/// as its dotted OID with the value's DER in hex. No BCL rendering is this string: <see cref="X500DistinguishedName.Name"/>
/// separates with <c>", "</c>, prints <c>S</c> and <c>E</c>, quotes instead of escaping and keeps a multi-valued RDN in
/// encoded order. Built on <see cref="X500DistinguishedName.EnumerateRelativeDistinguishedNames(bool)"/> and
/// <see cref="AsnReader"/>.
/// </remarks>
internal static class ZabbixCertificateName
{
    // OpenSSL's short names (crypto/objects/objects.txt) for the attribute types a certificate name carries: every one
    // OpenSSL 3.0 names in X.520's arc (2.5.4) and in the COSINE arc (0.9.2342.19200300.100.1), PKCS #9's name attributes
    // and the EV jurisdiction ones, each checked against `openssl x509 -nameopt RFC2253`. OpenSSL also names OIDs that are
    // not attributes of a name (algorithms, extensions, CMS attributes); a name that carries one prints it as an OID here.
    private static readonly FrozenDictionary<string, string> s_shortNames = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // X.520 (ITU-T X.520, RFC 4519)
        ["2.5.4.3"] = "CN",
        ["2.5.4.4"] = "SN",
        ["2.5.4.5"] = "serialNumber",
        ["2.5.4.6"] = "C",
        ["2.5.4.7"] = "L",
        ["2.5.4.8"] = "ST",
        ["2.5.4.9"] = "street",
        ["2.5.4.10"] = "O",
        ["2.5.4.11"] = "OU",
        ["2.5.4.12"] = "title",
        ["2.5.4.13"] = "description",
        ["2.5.4.14"] = "searchGuide",
        ["2.5.4.15"] = "businessCategory",
        ["2.5.4.16"] = "postalAddress",
        ["2.5.4.17"] = "postalCode",
        ["2.5.4.18"] = "postOfficeBox",
        ["2.5.4.19"] = "physicalDeliveryOfficeName",
        ["2.5.4.20"] = "telephoneNumber",
        ["2.5.4.21"] = "telexNumber",
        ["2.5.4.22"] = "teletexTerminalIdentifier",
        ["2.5.4.23"] = "facsimileTelephoneNumber",
        ["2.5.4.24"] = "x121Address",
        ["2.5.4.25"] = "internationaliSDNNumber",
        ["2.5.4.26"] = "registeredAddress",
        ["2.5.4.27"] = "destinationIndicator",
        ["2.5.4.28"] = "preferredDeliveryMethod",
        ["2.5.4.29"] = "presentationAddress",
        ["2.5.4.30"] = "supportedApplicationContext",
        ["2.5.4.31"] = "member",
        ["2.5.4.32"] = "owner",
        ["2.5.4.33"] = "roleOccupant",
        ["2.5.4.34"] = "seeAlso",
        ["2.5.4.35"] = "userPassword",
        ["2.5.4.36"] = "userCertificate",
        ["2.5.4.37"] = "cACertificate",
        ["2.5.4.38"] = "authorityRevocationList",
        ["2.5.4.39"] = "certificateRevocationList",
        ["2.5.4.40"] = "crossCertificatePair",
        ["2.5.4.41"] = "name",
        ["2.5.4.42"] = "GN",
        ["2.5.4.43"] = "initials",
        ["2.5.4.44"] = "generationQualifier",
        ["2.5.4.45"] = "x500UniqueIdentifier",
        ["2.5.4.46"] = "dnQualifier",
        ["2.5.4.47"] = "enhancedSearchGuide",
        ["2.5.4.48"] = "protocolInformation",
        ["2.5.4.49"] = "distinguishedName",
        ["2.5.4.50"] = "uniqueMember",
        ["2.5.4.51"] = "houseIdentifier",
        ["2.5.4.52"] = "supportedAlgorithms",
        ["2.5.4.53"] = "deltaRevocationList",
        ["2.5.4.54"] = "dmdName",
        ["2.5.4.65"] = "pseudonym",
        ["2.5.4.72"] = "role",
        ["2.5.4.97"] = "organizationIdentifier",
        ["2.5.4.98"] = "c3",
        ["2.5.4.99"] = "n3",
        ["2.5.4.100"] = "dnsName",
        // PKCS #9 (RFC 2985)
        ["1.2.840.113549.1.9.1"] = "emailAddress",
        ["1.2.840.113549.1.9.2"] = "unstructuredName",
        ["1.2.840.113549.1.9.7"] = "challengePassword",
        ["1.2.840.113549.1.9.8"] = "unstructuredAddress",
        // COSINE (RFC 4524)
        ["0.9.2342.19200300.100.1.1"] = "UID",
        ["0.9.2342.19200300.100.1.2"] = "textEncodedORAddress",
        ["0.9.2342.19200300.100.1.3"] = "mail",
        ["0.9.2342.19200300.100.1.4"] = "info",
        ["0.9.2342.19200300.100.1.5"] = "favouriteDrink",
        ["0.9.2342.19200300.100.1.6"] = "roomNumber",
        ["0.9.2342.19200300.100.1.7"] = "photo",
        ["0.9.2342.19200300.100.1.8"] = "userClass",
        ["0.9.2342.19200300.100.1.9"] = "host",
        ["0.9.2342.19200300.100.1.10"] = "manager",
        ["0.9.2342.19200300.100.1.11"] = "documentIdentifier",
        ["0.9.2342.19200300.100.1.12"] = "documentTitle",
        ["0.9.2342.19200300.100.1.13"] = "documentVersion",
        ["0.9.2342.19200300.100.1.14"] = "documentAuthor",
        ["0.9.2342.19200300.100.1.15"] = "documentLocation",
        ["0.9.2342.19200300.100.1.20"] = "homeTelephoneNumber",
        ["0.9.2342.19200300.100.1.21"] = "secretary",
        ["0.9.2342.19200300.100.1.22"] = "otherMailbox",
        ["0.9.2342.19200300.100.1.23"] = "lastModifiedTime",
        ["0.9.2342.19200300.100.1.24"] = "lastModifiedBy",
        ["0.9.2342.19200300.100.1.25"] = "DC",
        ["0.9.2342.19200300.100.1.26"] = "aRecord",
        ["0.9.2342.19200300.100.1.27"] = "pilotAttributeType27",
        ["0.9.2342.19200300.100.1.28"] = "mXRecord",
        ["0.9.2342.19200300.100.1.29"] = "nSRecord",
        ["0.9.2342.19200300.100.1.30"] = "sOARecord",
        ["0.9.2342.19200300.100.1.31"] = "cNAMERecord",
        ["0.9.2342.19200300.100.1.37"] = "associatedDomain",
        ["0.9.2342.19200300.100.1.38"] = "associatedName",
        ["0.9.2342.19200300.100.1.39"] = "homePostalAddress",
        ["0.9.2342.19200300.100.1.40"] = "personalTitle",
        ["0.9.2342.19200300.100.1.41"] = "mobileTelephoneNumber",
        ["0.9.2342.19200300.100.1.42"] = "pagerTelephoneNumber",
        ["0.9.2342.19200300.100.1.43"] = "friendlyCountryName",
        ["0.9.2342.19200300.100.1.44"] = "uid",
        ["0.9.2342.19200300.100.1.45"] = "organizationalStatus",
        ["0.9.2342.19200300.100.1.46"] = "janetMailbox",
        ["0.9.2342.19200300.100.1.47"] = "mailPreferenceOption",
        ["0.9.2342.19200300.100.1.48"] = "buildingName",
        ["0.9.2342.19200300.100.1.49"] = "dSAQuality",
        ["0.9.2342.19200300.100.1.50"] = "singleLevelQuality",
        ["0.9.2342.19200300.100.1.51"] = "subtreeMinimumQuality",
        ["0.9.2342.19200300.100.1.52"] = "subtreeMaximumQuality",
        ["0.9.2342.19200300.100.1.53"] = "personalSignature",
        ["0.9.2342.19200300.100.1.54"] = "dITRedirect",
        ["0.9.2342.19200300.100.1.55"] = "audio",
        ["0.9.2342.19200300.100.1.56"] = "documentPublisher",
        // EV jurisdiction (CA/Browser Forum EV Guidelines)
        ["1.3.6.1.4.1.311.60.2.1.1"] = "jurisdictionL",
        ["1.3.6.1.4.1.311.60.2.1.2"] = "jurisdictionST",
        ["1.3.6.1.4.1.311.60.2.1.3"] = "jurisdictionC",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The name as upstream prints it for the pin compare.</summary>
    /// <param name="name">The issuer or subject.</param>
    public static string Format(X500DistinguishedName name)
    {
        var text = new StringBuilder();
        foreach (X500RelativeDistinguishedName rdn in name.EnumerateRelativeDistinguishedNames(reversed: true))
        {
            if (text.Length > 0) text.Append(',');
            List<(string Oid, ReadOnlyMemory<byte> Value)> attributes = Attributes(rdn.RawData);
            for (int i = attributes.Count - 1; i >= 0; i--)
            {
                AppendAttribute(text, attributes[i].Oid, attributes[i].Value);
                if (i > 0) text.Append('+');
            }
        }
        return text.ToString();
    }

    private static List<(string Oid, ReadOnlyMemory<byte> Value)> Attributes(ReadOnlyMemory<byte> rdn)
    {
        var attributes = new List<(string, ReadOnlyMemory<byte>)>();
        AsnReader set = new AsnReader(rdn, AsnEncodingRules.DER).ReadSetOf();
        while (set.HasData)
        {
            AsnReader attribute = set.ReadSequence();
            attributes.Add((attribute.ReadObjectIdentifier(), attribute.ReadEncodedValue()));
        }
        return attributes;
    }

    private static void AppendAttribute(StringBuilder text, string oid, ReadOnlyMemory<byte> value)
    {
        if (!s_shortNames.TryGetValue(oid, out string? shortName))
        {
            text.Append(oid).Append("=#").Append(Convert.ToHexString(value.Span));      // XN_FLAG_DUMP_UNKNOWN_FIELDS
            return;
        }
        text.Append(shortName).Append('=');
        if (TryReadString(value, out string? decoded) && decoded is not null) Escape(text, decoded);
        else text.Append('#').Append(Convert.ToHexString(value.Span));                  // ASN1_STRFLGS_DUMP_UNKNOWN
    }

    private static bool TryReadString(ReadOnlyMemory<byte> value, out string? decoded)
    {
        var reader = new AsnReader(value, AsnEncodingRules.BER);
        Asn1Tag tag = reader.PeekTag();
        decoded = null;
        if (tag.TagClass != TagClass.Universal) return false;
        var type = (UniversalTagNumber)tag.TagValue;
        if (type is not (UniversalTagNumber.UTF8String or UniversalTagNumber.PrintableString or UniversalTagNumber.IA5String
            or UniversalTagNumber.T61String or UniversalTagNumber.BMPString or UniversalTagNumber.UniversalString
            or UniversalTagNumber.VisibleString or UniversalTagNumber.NumericString)) return false;
        decoded = reader.ReadCharacterString(type);
        return true;
    }

    // ASN1_STRFLGS_ESC_2253 | ESC_CTRL (ESC_MSB off): the RFC 2253 specials, a leading '#' or space, a trailing space,
    // and control characters as \XX.
    private static void Escape(StringBuilder text, string value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            bool special = c is ',' or '+' or '"' or '\\' or '<' or '>' or ';'
                           || (i == 0 && c is '#' or ' ')
                           || (i == value.Length - 1 && c == ' ');
            if (special) text.Append('\\').Append(c);
            else if (c < 0x20 || c == 0x7f) text.Append('\\').Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
            else text.Append(c);
        }
    }
}
