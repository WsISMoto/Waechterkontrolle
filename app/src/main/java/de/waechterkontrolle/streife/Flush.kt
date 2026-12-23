package de.waechterkontrolle.streife

import android.content.Context
import androidx.work.CoroutineWorker
import androidx.work.WorkerParameters

/** Sendet liegengebliebene Ereignisse im Hintergrund, sobald eine Internetverbindung besteht. */
class FlushWorker(ctx: Context, params: WorkerParameters) : CoroutineWorker(ctx, params) {
    override suspend fun doWork(): Result {
        App.init(applicationContext)
        if (!App.hasConfig()) return Result.success()
        App.flush()
        return if (App.countPending() > 0) Result.retry() else Result.success()
    }
}
