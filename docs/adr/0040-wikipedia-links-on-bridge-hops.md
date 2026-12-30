# 0040. Show Wikipedia links on Bridge Hops

A reader cannot tell from the model's sentence alone whether two Concepts are related. When a journey uses
Wikipedia, look for a link in either direction between the articles named by each Hop before saving the Bridge.
A link shows that the articles refer to one another. It cannot establish why, so the mark says "Linked on Wikipedia".

Ask for all adjacent pairs together within three seconds, using the existing Wikimedia request limit. Accept
normalized article titles. Skip missing titles, redirects and disambiguation pages to avoid guessing the intended
article or spending a Model Call. A missing link or an unavailable check never prevents a Bridge joining the map.

Keep the result with the incoming Hop on its Concept and with the closing Hop on its Bridge (ADR 0020).
True means linked, false means both articles were found without a direct link, and absent means unchecked.
This distinction travels in journey files from version 44. Opening an older Bridge makes no request.
Collecting link evidence is independent of assessing the sentence against Passages and repairing it.
