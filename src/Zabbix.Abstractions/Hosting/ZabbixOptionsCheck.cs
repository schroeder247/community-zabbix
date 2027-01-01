// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Community.Zabbix.Hosting;

/// <summary>
/// Holds what a component constructed directly was given to the validators a registration runs at start: the one rule for
/// every package, so a constructor's bad argument is an <see cref="ArgumentException"/> and a component's bad state an
/// <see cref="InvalidOperationException"/> (Framework Design Guidelines, standard exception types). It is also every
/// standalone builder's one <c>Build()</c> core.
/// </summary>
internal static class ZabbixOptionsCheck
{
    /// <summary>
    /// A validator's failure about one member, in the form the generated validators write a <c>ValidationResult</c>'s:
    /// <c>Member: sentence</c>. A reader that maps members to its own names (a PowerShell command's parameters) reads the
    /// member there, and never guesses it from the sentence.
    /// </summary>
    /// <param name="member">The options member the failure is about.</param>
    /// <param name="sentence">What is wrong and what to set.</param>
    /// <returns>The failed result.</returns>
    public static ValidateOptionsResult Fail(string member, string sentence) => ValidateOptionsResult.Fail(member + ": " + sentence);

    /// <summary>Refuses to start: the component's state is what is wrong (Framework Design Guidelines, standard exception types).</summary>
    /// <typeparam name="TOptions">The options.</typeparam>
    /// <param name="name">What the failure calls the component.</param>
    /// <param name="options">The options to check.</param>
    /// <param name="validators">The validators to run.</param>
    /// <exception cref="InvalidOperationException">A validator failed; the message says what to set, and the inner exception carries each failure.</exception>
    public static void RequireValid<TOptions>(string name, TOptions options, params IEnumerable<IValidateOptions<TOptions>> validators)
        where TOptions : class
    {
        string[] failures = Failures(name, options, validators);
        if (failures.Length > 0)
            throw new InvalidOperationException($"'{name}' cannot start as it is set: {string.Join(" ", failures)}", new OptionsValidationException(name, typeof(TOptions), failures));
    }

    /// <summary>Refuses an argument: what the caller just passed is what is wrong.</summary>
    /// <typeparam name="TOptions">The options.</typeparam>
    /// <param name="parameter">The parameter that holds them.</param>
    /// <param name="options">The options to check.</param>
    /// <param name="validators">The validators to run.</param>
    /// <exception cref="ArgumentException">A validator failed; the inner exception carries each failure.</exception>
    public static void RequireValidArgument<TOptions>(string parameter, TOptions options, params IEnumerable<IValidateOptions<TOptions>> validators)
        where TOptions : class
    {
        string[] failures = Failures(parameter, options, validators);
        if (failures.Length > 0) throw InvalidArgument(parameter, new OptionsValidationException(parameter, typeof(TOptions), failures));
    }

    /// <summary>
    /// Refuses an argument a container's validation failed: what the caller just passed is what is wrong, as a constructor
    /// that composes its component in a container of its own finds out.
    /// </summary>
    /// <param name="parameter">The parameter that holds what failed.</param>
    /// <param name="failure">The validation's failure, kept as the inner exception.</param>
    /// <returns>The exception to throw: its message is the failures, each a sentence.</returns>
    public static ArgumentException InvalidArgument(string parameter, OptionsValidationException failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return new ArgumentException(string.Join(" ", failure.Failures), parameter, failure);
    }

    /// <summary>
    /// The one <c>Build()</c> of the standalone builders (ADR 0013 section 1): the container <paramref name="compose"/> builds,
    /// checked as a host checks at start (every registration it can construct, and the options it validates on start), and
    /// what <paramref name="take"/> makes of it. What fails is the builder's state: an <see cref="InvalidOperationException"/>
    /// that says what to set, with the failure inside. A failure releases what the container built.
    /// </summary>
    /// <typeparam name="TContainer">The container.</typeparam>
    /// <typeparam name="T">What the builder builds.</typeparam>
    /// <param name="what">What the message calls it: <c>The wire client</c>, <c>The push agent 'edge'</c>.</param>
    /// <param name="compose">Builds the container, validating every registration it can construct and their scopes.</param>
    /// <param name="take">Resolves what was built and hands it the container to own.</param>
    /// <returns>What was built.</returns>
    /// <exception cref="InvalidOperationException">A registration can't be built, or the options don't validate.</exception>
    public static T Build<TContainer, T>(string what, Func<TContainer> compose, Func<TContainer, T> take)
        where TContainer : IServiceProvider
        => Build(compose, take, failure => Unbuilt(what, failure));

    /// <summary>
    /// <see cref="Build{TContainer, T}(string, Func{TContainer}, Func{TContainer, T})"/> for a caller that says what a failure
    /// becomes: a constructor that composes its component in a container of its own refuses its argument instead.
    /// </summary>
    /// <typeparam name="TContainer">The container.</typeparam>
    /// <typeparam name="T">What is built.</typeparam>
    /// <param name="compose">Builds the container, validating every registration it can construct and their scopes.</param>
    /// <param name="take">Resolves what was built and hands it the container to own.</param>
    /// <param name="refuse">What a registration that can't be built, or options that don't validate, become.</param>
    /// <returns>What was built.</returns>
    public static T Build<TContainer, T>(Func<TContainer> compose, Func<TContainer, T> take, Func<Exception, Exception> refuse)
        where TContainer : IServiceProvider
    {
        TContainer container;
        try
        {
            container = compose();
        }
        catch (AggregateException unbuildable)
        {
            throw refuse(unbuildable);
        }
        bool taken = false;
        try
        {
#if NET11_0_OR_GREATER
            // .NET 11 marks the synchronous startup validator obsolete in favour of IAsyncStartupValidator, and keeps it for
            // synchronous validation: ValidateOnStart registers its one validator under both contracts, and the synchronous
            // path runs every validator (Microsoft.Extensions.Options, OptionsBuilderExtensions.ValidateOnStart). Build() is
            // synchronous (ADR 0013, section 1), so it stays on that path rather than block on the asynchronous one.
#pragma warning disable SYSLIB0066
            container.GetService<IStartupValidator>()?.Validate();
#pragma warning restore SYSLIB0066
#else
            container.GetService<IStartupValidator>()?.Validate();
#endif
            T built = take(container);
            taken = true;
            return built;
        }
        catch (Exception invalid) when (invalid is OptionsValidationException
                                        || (invalid is AggregateException { InnerExceptions: var each } && each.All(static failure => failure is OptionsValidationException)))
        {
            throw refuse(invalid);
        }
        finally
        {
            if (!taken) Release(container);
        }
    }

    /// <summary>What fails a builder's <c>Build()</c>: its state. The message says what to set, and the failure inside holds each one.</summary>
    /// <param name="what">What the message calls what was being built.</param>
    /// <param name="failure">The container's or the options' failure.</param>
    /// <returns>The exception to throw.</returns>
    public static InvalidOperationException Unbuilt(string what, Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        string reasons = failure is AggregateException { InnerExceptions: var inner } ? string.Join("; ", inner.Select(each => each.Message)) : failure.Message;
        return new InvalidOperationException($"{what} can't be built as it's set: {reasons}", failure);
    }

    // A failed build releases what the container built; a service disposable only asynchronously finishes on its own, as a
    // store's last commit does, and the build's own failure is the one the caller gets.
    private static void Release(IServiceProvider container)
    {
        if (container is IAsyncDisposable disposable)
        {
            ValueTask releasing = disposable.DisposeAsync();
            if (!releasing.IsCompletedSuccessfully) _ = releasing.AsTask();
        }
        else
        {
            (container as IDisposable)?.Dispose();
        }
    }

    private static string[] Failures<TOptions>(string name, TOptions options, IEnumerable<IValidateOptions<TOptions>> validators)
        where TOptions : class
        => [.. validators.Select(validator => validator.Validate(name, options)).Where(result => result.Failed).SelectMany(result => result.Failures ?? [])];
}
