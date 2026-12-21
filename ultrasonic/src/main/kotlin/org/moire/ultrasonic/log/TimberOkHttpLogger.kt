package org.moire.ultrasonic.log

import okhttp3.logging.HttpLoggingInterceptor
import timber.log.Timber

/**
 * Timber Logging implementation for HttpLoggingInterceptor.
 * Request lines carry the server address and the credentials (u, p, t, s) in the query:
 * both are masked before anything reaches the log.
 */
class TimberOkHttpLogger : HttpLoggingInterceptor.Logger {
    override fun log(message: String) {
        Timber.d(redact(message))
    }

    companion object {
        private val HOST = Regex("""(https?://)[^/\s?#]+""")
        private val CREDENTIAL = Regex("""([?&](?:u|p|t|s)=)[^&\s]*""")

        fun redact(message: String): String =
            message.replace(HOST, "$1<host>").replace(CREDENTIAL, "$1*")
    }
}
