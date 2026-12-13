using System;
using Microsoft.Kiota.Abstractions.Serialization;

namespace Soenneker.Stripe.Client;

internal sealed class StripeSerializationWriterFactory : ISerializationWriterFactory
{
    public string ValidContentType => "application/x-www-form-urlencoded";

    public ISerializationWriter GetSerializationWriter(string contentType) =>
        contentType.StartsWith(ValidContentType, StringComparison.Ordinal) &&
        (contentType.Length == ValidContentType.Length || contentType[ValidContentType.Length] == ';')
            ? new StripeFormSerializationWriter()
            : SerializationWriterFactoryRegistry.DefaultInstance.GetSerializationWriter(contentType);
}
