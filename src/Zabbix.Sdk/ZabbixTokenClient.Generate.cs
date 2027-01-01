// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
namespace Community.Zabbix;

public partial class ZabbixTokenClient
{
    /// <summary>
    /// <c>token.generate</c> for one token (writes): replaces its secret and answers the new one, which the server shows only
    /// in this reply. The secret it had stops working.
    /// </summary>
    /// <param name="id">The id of the token to generate the secret of.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The token's id and its new secret, which the record's text form leaves out.</returns>
    /// <exception cref="ZabbixApiException">The server answered <c>token.generate</c> with an error (<see cref="ZabbixApiException.Kind"/> classifies it).</exception>
    /// <exception cref="HttpRequestException">The request could not be sent, or the server answered with an HTTP failure status.</exception>
    /// <exception cref="TimeoutException">The reply did not arrive within the call's deadline (<see cref="ZabbixClientOptions.Timeouts"/>).</exception>
    /// <exception cref="InvalidDataException">The reply is not the API's answer to this request, or holds no token.</exception>
    public virtual async Task<ZabbixGeneratedToken> GenerateAsync(ZabbixTokenId id, CancellationToken cancellationToken = default)
        => await GenerateAsync([id], cancellationToken).ConfigureAwait(false) is [{ } token, ..]
            ? token
            : throw new InvalidDataException($"The server answered token.generate for token {id} without a token.");
}
