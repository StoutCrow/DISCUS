/*
 * MainActivity.kt
 * Copyright (C) 2009-2023 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.activity

import android.app.SearchManager
import android.content.Context
import android.content.ContextWrapper
import android.content.Intent
import android.content.res.ColorStateList
import android.content.res.Resources
import android.graphics.Color
import android.media.AudioManager
import android.os.Build
import android.os.Bundle
import android.provider.MediaStore
import android.provider.SearchRecentSuggestions
import android.view.Menu
import android.view.MenuInflater
import android.view.MenuItem
import android.view.MotionEvent
import android.view.View
import android.widget.ImageView
import android.widget.TextView
import androidx.activity.OnBackPressedCallback
import androidx.appcompat.widget.SearchView
import androidx.appcompat.widget.Toolbar
import androidx.core.content.ContextCompat
import androidx.core.graphics.Insets
import androidx.core.view.GravityCompat
import androidx.core.view.MenuProvider
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.children
import androidx.core.view.isVisible
import androidx.drawerlayout.widget.DrawerLayout
import androidx.fragment.app.FragmentContainerView
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.navigation.NavController
import androidx.navigation.findNavController
import androidx.navigation.fragment.NavHostFragment
import androidx.navigation.fragment.findNavController
import androidx.navigation.ui.AppBarConfiguration
import androidx.navigation.ui.navigateUp
import androidx.navigation.ui.onNavDestinationSelected
import androidx.navigation.ui.setupActionBarWithNavController
import androidx.navigation.ui.setupWithNavController
import com.google.android.material.bottomnavigation.BottomNavigationView
import com.google.android.material.button.MaterialButton
import com.google.android.material.color.MaterialColors
import com.google.android.material.navigation.NavigationView
import java.io.IOException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.android.ext.android.get
import org.koin.android.ext.android.inject
import org.koin.androidx.scope.ScopeActivity
import org.koin.androidx.viewmodel.ext.android.viewModel
import org.moire.ultrasonic.NavigationGraphDirections
import org.moire.ultrasonic.R
import org.moire.ultrasonic.app.UApp
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.LibraryAccessState
import org.moire.ultrasonic.data.ServerSettingDao
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.SearchCriteria
import org.moire.ultrasonic.fragment.LibraryFragment
import org.moire.ultrasonic.fragment.MultiListFragment
import org.moire.ultrasonic.fragment.SearchFragment
import org.moire.ultrasonic.fragment.ViewSheet
import org.moire.ultrasonic.link.DeviceLink
import org.moire.ultrasonic.link.HomeNetwork
import org.moire.ultrasonic.link.PairedDevices
import org.moire.ultrasonic.link.RoomGuest
import org.moire.ultrasonic.model.ServerSettingsModel
import org.moire.ultrasonic.provider.SearchSuggestionProvider
import org.moire.ultrasonic.provider.UltrasonicAppWidgetProvider
import org.moire.ultrasonic.provider.WidgetTaps
import org.moire.ultrasonic.service.AppUpdates
import org.moire.ultrasonic.service.DownloadManager
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.QueueReplacer
import org.moire.ultrasonic.service.QuickAction
import org.moire.ultrasonic.service.QuickActions
import org.moire.ultrasonic.service.SharedQueue
import org.moire.ultrasonic.service.Taste
import org.moire.ultrasonic.service.UltrasonicBus
import org.moire.ultrasonic.truck.TruckSchedule
import org.moire.ultrasonic.util.CacheCleaner
import org.moire.ultrasonic.util.Constants
import org.moire.ultrasonic.util.GestureSettings
import org.moire.ultrasonic.util.IconColour
import org.moire.ultrasonic.util.InfoDialog
import org.moire.ultrasonic.util.LocaleHelper
import org.moire.ultrasonic.util.NotificationUtil
import org.moire.ultrasonic.util.ServerColor
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.util.ShortcutUtil
import org.moire.ultrasonic.util.Storage
import org.moire.ultrasonic.util.UiUtil
import org.moire.ultrasonic.util.UiUtil.themeColor
import org.moire.ultrasonic.util.UncaughtExceptionHandler
import org.moire.ultrasonic.util.Util
import org.moire.ultrasonic.util.toMediaItem
import org.moire.ultrasonic.view.BehindPlayer
import org.moire.ultrasonic.view.PageBackdrop
import org.moire.ultrasonic.view.PageMotion
import org.moire.ultrasonic.view.TourLayer
import org.moire.ultrasonic.view.TurningLogo
import org.moire.ultrasonic.view.analog.UserTouch
import timber.log.Timber

/**
 * The main (and only) Activity of Ultrasonic which loads all other screens as Fragments.
 * Because this is the only Activity we have to manage the apps lifecycle through this activity
 * onCreate/onResume/onDestroy methods...
 */
@Suppress("TooManyFunctions")
class MainActivity : ScopeActivity() {
    private var videoMenuItem: MenuItem? = null
    private var bookmarksMenuItem: MenuItem? = null
    private var sharesMenuItem: MenuItem? = null
    private var podcastsMenuItem: MenuItem? = null

    private var nowPlayingView: FragmentContainerView? = null
    private var nowPlayingHidden = false
    private var bottomBar: View? = null
    private var syncBar: SyncBar? = null
    private var navigationView: NavigationView? = null
    private var drawerLayout: DrawerLayout? = null
    private var host: NavHostFragment? = null
    private var selectServerButton: MaterialButton? = null
    private var selectServerDropdownImage: ImageView? = null
    private var headerBackgroundImage: ImageView? = null
    private var automaticOfflineBanner: View? = null
    private var automaticOfflineBannerText: TextView? = null

    // We store the last search string in this variable.
    // Seems a bit like a hack, is there a better way?
    var searchQuery: String? = null
    private var searchField: SearchView? = null

    private var logo: TurningLogo? = null

    private lateinit var appBarConfiguration: AppBarConfiguration

    private val tabSwiper = TabSwiper(
        content = { findViewById(R.id.nav_host_fragment) },
        tabs = { findViewById(R.id.bottom_nav) },
        enabled = {
            GestureSettings.tabSwipes &&
                currentFragmentId in appBarConfiguration.topLevelDestinations
        },
        inside = { step ->
            val page = host?.childFragmentManager?.primaryNavigationFragment
            (page as? LibraryFragment)?.step(step) == true
        },
        onSwitch = { arrivedBySwipe = true }
    )

    // Swiping past Search must not open the keyboard: it would cover the next swipe. Stays true
    // until the next touch, because the menu is prepared more than once per tab change.
    private var arrivedBySwipe = false

    override fun onUserInteraction() {
        super.onUserInteraction()
        UserTouch.seen.tryEmit(Unit)
    }

    /** Also when a dialog closes, such as the first welcome. */
    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus) tour.look()
    }

    override fun dispatchTouchEvent(event: MotionEvent): Boolean {
        if (TourLayer.isUp(this)) return super.dispatchTouchEvent(event) // no swipe to another tab
        if (event.actionMasked == MotionEvent.ACTION_DOWN) arrivedBySwipe = false
        val taken = tabSwiper.onTouch(event) { super.dispatchTouchEvent(it) }
        return taken || super.dispatchTouchEvent(event)
    }

    private val serverSettingsModel: ServerSettingsModel by viewModel()
    private val playback: PlaybackRepository by inject()
    private val sharedQueue: SharedQueue by inject()
    private val taste: Taste by inject()
    private val queueReplacer: QueueReplacer by inject()
    private val deviceLink: DeviceLink by inject()
    private val room: RoomGuest by inject()
    private val pairedDevices: PairedDevices by inject()
    private val appUpdates: AppUpdates by inject()
    val viewSheet = ViewSheet(this) { host?.childFragmentManager?.primaryNavigationFragment }
    val updateOffer by lazy { UpdateOffer(this, appUpdates) }
    val devicePairing by lazy { DevicePairing(this, deviceLink, pairedDevices) }
    private val cacheCleaner: CacheCleaner by inject()
    private val activeServerProvider: ActiveServerProvider by inject()
    private val musicServiceFactory: MusicServiceFactory by inject()
    private val serverRepository: ServerSettingDao by inject()
    private val downloadManager: DownloadManager by inject()

    private var currentFragmentId: Int = 0
    private val tour by lazy { PhoneTour(this, playback) { currentFragmentId } }
    private var currentEntryId: String? = null
    private val pageMotion = PageMotion()
    private var cachedServerCount: Int = 0

    override fun onCreate(savedInstanceState: Bundle?) {
        Timber.d("onCreate called")

        // First check if Koin has been started
        if (UApp.instance != null && !UApp.instance!!.initiated) {
            Timber.d("Starting Koin")
            UApp.instance!!.startKoin()
        } else {
            Timber.d("No need to start Koin")
        }

        setUncaughtExceptionHandler()
        UiUtil.applyTheme(this)

        super.onCreate(savedInstanceState)
        RoomActivity.openFrom(this, room)

        WindowCompat.setDecorFitsSystemWindows(window, false)
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.VANILLA_ICE_CREAM) {
            @Suppress("DEPRECATION")
            window.navigationBarColor = Color.TRANSPARENT
        }
        // The app colours the area behind the system buttons itself; no white strip over it.
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            window.isNavigationBarContrastEnforced = false
        }
        volumeControlStream = AudioManager.STREAM_MUSIC
        setContentView(R.layout.navigation_activity)
        updateSystemBarAppearance()
        nowPlayingView = findViewById(R.id.now_playing_fragment)
        bottomBar = findViewById(R.id.bottom_bar)
        syncBar = SyncBar(this).also { it.start() }
        setupInsets()
        navigationView = findViewById(R.id.nav_view)
        drawerLayout = findViewById(R.id.drawer_layout)
        automaticOfflineBanner = findViewById(R.id.automatic_offline_banner)
        automaticOfflineBannerText = findViewById(R.id.automatic_offline_banner_text)
        findViewById<MaterialButton>(R.id.automatic_offline_refresh).setOnClickListener {
            retryAutomaticOfflineConnection()
        }

        setupDrawerLayout(drawerLayout!!)

        val toolbar = findViewById<Toolbar>(R.id.toolbar)
        setSupportActionBar(toolbar)
        logo = TurningLogo(this, playback)

        host = supportFragmentManager
            .findFragmentById(R.id.nav_host_fragment) as NavHostFragment? ?: return

        val navController = host!!.navController
        host!!.childFragmentManager.registerFragmentLifecycleCallbacks(pageMotion, false)

        // The bottom tabs are the top level; every other screen gets a back arrow. The
        // side drawer is gone from view: its pages live on Home and in Settings.
        drawerLayout?.setDrawerLockMode(DrawerLayout.LOCK_MODE_LOCKED_CLOSED)
        appBarConfiguration = AppBarConfiguration(
            setOf(
                R.id.mainFragment,
                R.id.libraryFragment,
                R.id.collectionFragment,
                R.id.searchFragment
            )
        )

        setupActionBarWithNavController(navController, appBarConfiguration)
        setupBottomNav(navController)

        setupNavigationMenu(navController)

        val backdrop = findViewById<PageBackdrop>(R.id.page_backdrop)

        navController.addOnDestinationChangedListener { controller, destination, _ ->
            copyScreenBehindPlayer(controller)
            // The page that opens brings its own colour, if it has one.
            backdrop.leave()
            val dest: String = try {
                resources.getResourceName(destination.id)
            } catch (ignored: Resources.NotFoundException) {
                destination.id.toString()
            }
            Timber.d("Navigated to $dest")

            currentFragmentId = destination.id
            updateSystemBarAppearance()
            // The player is a card with a handle instead of the toolbar.
            toolbar.isVisible = currentFragmentId != R.id.playerFragment
            logo?.show(currentFragmentId == R.id.mainFragment)
            renderAccessState(activeServerProvider.getLibraryAccessState())

            // The player has its own controls and the server form its own buttons: no bottom
            // bar there. Insets are asked for again so the content padding follows.
            placeBottomBar()
            findViewById<View>(R.id.navigation_content)?.let(ViewCompat::requestApplyInsets)
            // The search field belongs to the Search tab only.
            invalidateMenu()
            if (currentFragmentId == R.id.playerFragment) {
                hideNowPlaying()
            } else {
                if (!nowPlayingHidden) showNowPlaying()
            }
            tour.look()
        }

        val content = findViewById<View>(R.id.navigation_content)
        QueueOffer(this, sharedQueue, playback, queueReplacer).start(content)
        QueueUndo(this, queueReplacer).start(content)
        updateOffer.start(content)
        CarOffer(this) { CarActivity.open(this) }.start(content)
        devicePairing.onIntent(intent)
        handleSpinIntent(intent)

        // Determine if this is a first run
        val showWelcomeScreen = UApp.instance!!.isFirstRun

        // This is a first run with only the demo entry inside the database
        // We set the active server to the demo one and show the welcome dialog
        if (showWelcomeScreen) {
            showWelcomeDialog()
        }

        // Ask for permission to send notifications
        NotificationUtil.ensurePermissionToPostNotification(this)

        lifecycleScope.launch {
            UltrasonicBus.dismissNowPlayingCommand.collect {
                nowPlayingHidden = true
                hideNowPlaying()
            }
        }

        lifecycleScope.launch {
            playback.snapshot.collect {
                if (it.currentMediaItem != null) {
                    showNowPlaying()
                } else {
                    hideNowPlaying()
                }
            }
        }

        lifecycleScope.launch {
            UltrasonicBus.themeChangedEvent.collect {
                UltrasonicAppWidgetProvider.refresh(applicationContext)
                recreate()
            }
        }

        lifecycleScope.launch {
            UltrasonicBus.activeServerChanged.collect {
                updateNavigationHeaderForServer()
                setMenuForServerCapabilities()
            }
        }

        lifecycleScope.launch(Dispatchers.IO) {
            taste.refresh()
            UltrasonicBus.activeServerChanged.collect { taste.refresh() }
        }

        // The StateFlow delivers the current state on collection, no separate
        // initial render is necessary. MainActivity runs on the main thread.
        lifecycleScope.launch {
            activeServerProvider.accessState.collect(::renderAccessState)
        }

        serverRepository.liveServerCount().observe(this) { count ->
            cachedServerCount = count ?: 0
            updateNavigationHeaderForServer()
        }

        // Setup app shortcuts on supported devices, but not on first start, when the server
        // is not configured yet.
        if (!UApp.instance!!.isFirstRun) {
            ShortcutUtil.registerShortcuts(this)
        }

        // Register our options menu
        addMenuProvider(
            searchMenuProvider,
            this,
            Lifecycle.State.RESUMED
        )
    }

    private fun renderAccessState(state: LibraryAccessState) {
        val automaticFallback = state.automaticOfflineReason != null
        automaticOfflineBanner?.isVisible =
            automaticFallback && currentFragmentId != R.id.playerFragment
        if (automaticFallback) {
            automaticOfflineBannerText?.setText(R.string.automatic_offline_banner)
        }
    }

    private fun retryAutomaticOfflineConnection() {
        if (activeServerProvider.getLibraryAccessState().automaticOfflineReason == null) return
        // Make the selected online service available for this attempt. A transport failure will
        // publish automatic-offline state again; API/auth failures intentionally do not.
        activeServerProvider.restoreOnline()
        lifecycleScope.launch(Dispatchers.IO) {
            try {
                musicServiceFactory.getMusicService().ping()
            } catch (error: IOException) {
                activeServerProvider.reportNetworkFailure(error)
            }
        }
    }

    private val searchMenuProvider: MenuProvider = object : MenuProvider {
        override fun onPrepareMenu(menu: Menu) {
            setupSearchField(menu)
            val home = currentFragmentId == R.id.mainFragment
            menu.findItem(R.id.action_view).isVisible = home
            menu.findItem(R.id.action_settings).isVisible = home
        }

        override fun onCreateMenu(menu: Menu, inflater: MenuInflater) {
            inflater.inflate(R.menu.search_view_menu, menu)
        }

        override fun onMenuItemSelected(item: MenuItem): Boolean {
            when (item.itemId) {
                R.id.action_view -> viewSheet.show()
                R.id.action_settings -> host?.navController?.navigate(R.id.settingsFragment)
                else -> return false
            }
            return true
        }
    }

    fun setupSearchField(menu: Menu) {
        Timber.i("Recreating search field")
        val searchManager = getSystemService(SEARCH_SERVICE) as SearchManager
        val searchItem = menu.findItem(R.id.action_search)
        val searchView = searchItem.actionView as SearchView
        searchField = searchView
        searchView.maxWidth = Int.MAX_VALUE
        val searchableInfo = searchManager.getSearchableInfo(this.componentName)
        searchView.setSearchableInfo(searchableInfo)
        searchView.setIconifiedByDefault(false)
        searchView.queryHint = getString(R.string.search_hint)
        searchView.setBackgroundResource(R.drawable.search_field)
        // Only the field itself is drawn, not the line under its text.
        searchView.findViewById<View>(androidx.appcompat.R.id.search_plate)?.background = null

        // The Search tab is the way in: the field shows there only, open and ready to type.
        val onSearch = currentFragmentId == R.id.searchFragment
        searchItem.isVisible = onSearch
        if (onSearch && searchQuery == null && searchView.query.isEmpty()) {
            // Back from a result: the text belongs to the results that are still there.
            searchQuery = searchFragment()?.shownQuery?.takeIf(String::isNotEmpty)
            if (searchQuery == null) searchView.requestFocus()
        }
        if (arrivedBySwipe) searchView.clearFocus()

        if (searchQuery != null) {
            searchView.setQuery(searchQuery, false)
            searchView.clearFocus()
            // Restore search text only once!
            searchQuery = null
        }

        // Set after the restore above, so putting the old text back does not search again.
        searchView.setOnQueryTextListener(object : SearchView.OnQueryTextListener {
            override fun onQueryTextSubmit(query: String?): Boolean = false

            override fun onQueryTextChange(newText: String?): Boolean {
                // Only while the results are on screen: typing elsewhere never searches.
                if (currentFragmentId == R.id.searchFragment) {
                    searchFragment()?.searchAsYouType(newText.orEmpty())
                }
                return false
            }
        })
    }

    private fun searchFragment() =
        host?.childFragmentManager?.primaryNavigationFragment as? SearchFragment

    /** Searches for [query] as if it had been typed. */
    fun search(query: String) {
        searchField?.setQuery(query, false)
        searchField?.clearFocus()
    }

    private fun setupDrawerLayout(drawerLayout: DrawerLayout) {
        // Set initial state passed on drawer state
        closeNavigationDrawerOnBack.isEnabled = drawerLayout.isOpen

        // Add the back press listener
        onBackPressedDispatcher.addCallback(this, closeNavigationDrawerOnBack)

        // Listen to changes in the drawer state and enable the back press listener accordingly.
        drawerLayout.addDrawerListener(object : DrawerLayout.DrawerListener {
            override fun onDrawerSlide(drawerView: View, slideOffset: Float) {
                // Nothing
            }

            override fun onDrawerOpened(drawerView: View) {
                closeNavigationDrawerOnBack.isEnabled = true
            }

            override fun onDrawerClosed(drawerView: View) {
                closeNavigationDrawerOnBack.isEnabled = false
            }

            override fun onDrawerStateChanged(newState: Int) {
                // Nothing
            }
        })
    }

    override fun onResume() {
        Timber.d("onResume called")
        super.onResume()

        Storage.reset()

        lifecycleScope.launch(Dispatchers.IO) {
            Storage.checkForErrorsWithCustomRoot()
        }

        setMenuForServerCapabilities()

        cacheCleaner.clean()

        if (!nowPlayingHidden) {
            showNowPlaying()
        } else {
            hideNowPlaying()
        }
    }

    /*
     * Attention: onDestroy does not mean that the app is necessarily being killed.
     * Also rotating the screen will call onDestroy() and then onCreate()
     */
    override fun onDestroy() {
        Timber.d("onDestroy called")
        super.onDestroy()
    }

    private fun updateNavigationHeaderForServer() {
        val activeServer = activeServerProvider.getActiveServer()

        if (cachedServerCount == 0) {
            selectServerButton?.text = getString(R.string.main_setup_server, activeServer.name)
        } else {
            selectServerButton?.text = activeServer.name
        }

        val foregroundColor =
            ServerColor.getForegroundColor(this, activeServer.color)
        val backgroundColor =
            ServerColor.getBackgroundColor(this, activeServer.color)

        if (activeServer.index == 0) {
            selectServerButton?.icon =
                ContextCompat.getDrawable(this, R.drawable.ic_menu_screen_on_off)
        } else {
            selectServerButton?.icon =
                ContextCompat.getDrawable(this, R.drawable.ic_menu_select_server)
        }

        selectServerButton?.iconTint = ColorStateList.valueOf(foregroundColor)
        selectServerButton?.setTextColor(foregroundColor)
        selectServerDropdownImage?.imageTintList = ColorStateList.valueOf(foregroundColor)
        headerBackgroundImage?.setBackgroundColor(backgroundColor)
    }

    private fun setupNavigationMenu(navController: NavController) {
        navigationView?.setupWithNavController(navController)

        // The fragments which expect SafeArgs need to be navigated to with SafeArgs (even when
        // they are empty)!
        navigationView?.setNavigationItemSelectedListener {
            when (it.itemId) {
                R.id.mediaLibraryFragment -> {
                    navController.navigate(NavigationGraphDirections.toMediaLibrary())
                }

                R.id.bookmarksFragment -> {
                    navController.navigate(NavigationGraphDirections.toBookmarks())
                }

                R.id.trackCollectionFragment -> {
                    navController.navigate(
                        NavigationGraphDirections.toTrackCollection(
                            getVideos = true
                        )
                    )
                }

                R.id.menu_exit -> {
                    setResult(Constants.RESULT_CLOSE_ALL)
                    finish()
                    exit()
                }

                else -> navController.navigate(it.itemId)
            }
            drawerLayout?.closeDrawer(GravityCompat.START)
            true
        }

        bookmarksMenuItem = navigationView?.menu?.findItem(R.id.bookmarksFragment)
        sharesMenuItem = navigationView?.menu?.findItem(R.id.sharesFragment)
        podcastsMenuItem = navigationView?.menu?.findItem(R.id.podcastFragment)
        videoMenuItem = navigationView?.menu?.findItem(R.id.trackCollectionFragment)

        selectServerButton =
            navigationView?.getHeaderView(0)?.findViewById(R.id.header_select_server)
        selectServerDropdownImage =
            navigationView?.getHeaderView(0)?.findViewById(R.id.edit_server_button)

        val onClick: (View) -> Unit = {
            if (drawerLayout?.isDrawerVisible(GravityCompat.START) == true) {
                this.drawerLayout?.closeDrawer(GravityCompat.START)
            }
            navController.navigate(R.id.serverSelectorFragment)
        }

        selectServerButton?.setOnClickListener(onClick)
        selectServerDropdownImage?.setOnClickListener(onClick)

        headerBackgroundImage =
            navigationView?.getHeaderView(0)?.findViewById(R.id.img_header_bg)
    }

    private val closeNavigationDrawerOnBack = object : OnBackPressedCallback(true) {
        override fun handleOnBackPressed() {
            drawerLayout?.closeDrawer(GravityCompat.START)
        }
    }

    override fun onCreateOptionsMenu(menu: Menu): Boolean {
        val retValue = super.onCreateOptionsMenu(menu)
        if (navigationView == null) {
            menuInflater.inflate(R.menu.navigation_drawer, menu)
            return true
        }
        return retValue
    }

    override fun onOptionsItemSelected(item: MenuItem): Boolean {
        val navController = findNavController(R.id.nav_host_fragment)
        // Check if this item ID exists in the nav graph
        val destinationExists = navController.graph.findNode(item.itemId) != null
        return if (destinationExists) {
            item.onNavDestinationSelected(navController) || super.onOptionsItemSelected(item)
        } else {
            // Let the fragments handle their own menu items
            super.onOptionsItemSelected(item)
        }
    }

    override fun onSupportNavigateUp(): Boolean {
        // This override is required by design when using setupActionBarWithNavController()
        // with an AppBarConfiguration. It ensures that the Up button behavior is correctly
        // delegated — either navigating "up" in the back stack, or opening the drawer if
        // we're at a top-level destination.
        return findNavController(R.id.nav_host_fragment).navigateUp(appBarConfiguration) ||
            super.onSupportNavigateUp()
    }

    override fun onStart() {
        super.onStart()
        if (HomeNetwork.allowed) deviceLink.start()
        TruckSchedule.onOpen(applicationContext)
    }

    override fun onStop() {
        super.onStop()
        deviceLink.stop()
        if (playback.snapshot.value.isPlaying) {
            LockPlayer.onLeave(this)
        }
        if (!isChangingConfigurations) IconColour.apply(this)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        if (devicePairing.onIntent(intent)) return
        if (handleSpinIntent(intent)) return

        when (intent.action) {
            // From a shortcut that was put on the home screen before there were several.
            Constants.INTENT_PLAY_RANDOM_SONGS ->
                get<QuickActions>().start(QuickAction.SHUFFLE_ALL)

            Constants.INTENT_OPEN_PAGE -> openPage(intent)

            Intent.ACTION_MAIN -> {
                if (intent.getBooleanExtra(Constants.INTENT_SHOW_PLAYER, false)) {
                    findNavController(R.id.nav_host_fragment).navigate(R.id.playerFragment)
                }
            }

            Intent.ACTION_SEARCH -> {
                searchQuery = intent.getStringExtra(SearchManager.QUERY)
                handleSearchIntent(searchQuery, false)
            }

            MediaStore.INTENT_ACTION_MEDIA_PLAY_FROM_SEARCH -> {
                searchQuery = intent.getStringExtra(SearchManager.QUERY)
                handleSearchIntent(searchQuery, true)
            }
        }
    }

    /** Navigates to the album or search matching a `discus://spin?album=...&artist=...` QR tag. */
    private fun handleSpinIntent(intent: Intent?): Boolean {
        val uri = intent?.data ?: return false
        if (uri.scheme != "discus" || uri.host != "spin") return false
        intent.data = null

        val album = uri.getQueryParameter("album")?.trim().orEmpty()
        val artist = uri.getQueryParameter("artist")?.trim().orEmpty()
        val query = listOf(album, artist).filter { it.isNotEmpty() }.joinToString(" ")
        if (query.isEmpty()) {
            UiUtil.toast("No album or artist found in QR tag", this)
            return true
        }

        lifecycleScope.launch {
            val result = withContext(Dispatchers.IO) {
                runCatching {
                    musicServiceFactory.getMusicService()
                        .search(
                            SearchCriteria(query, artistCount = 10, albumCount = 20, songCount = 0)
                        )
                }.getOrNull()
            }
            if (result == null) {
                UiUtil.toast("Couldn't look up \"$query\"", this@MainActivity)
                return@launch
            }
            val matchedAlbum = pickSpinAlbum(result.albums, album, artist)
            if (matchedAlbum != null) {
                val action = NavigationGraphDirections.toTrackCollection(
                    id = matchedAlbum.id,
                    isAlbum = true,
                    name = matchedAlbum.title ?: matchedAlbum.name ?: album
                )
                findNavController(R.id.nav_host_fragment).navigate(action)
            } else if (album.isEmpty() && artist.isNotEmpty() && result.artists.isNotEmpty()) {
                val action = NavigationGraphDirections.toSearchFragment(artist, false)
                findNavController(R.id.nav_host_fragment).navigate(action)
            } else {
                val label = if (album.isNotEmpty() && artist.isNotEmpty()) {
                    "\"$album\" by $artist"
                } else {
                    "\"$query\""
                }
                UiUtil.toast("Album not found: $label", this@MainActivity)
            }
        }
        return true
    }

    private fun pickSpinAlbum(albums: List<Album>, album: String, artist: String): Album? {
        if (albums.isEmpty() || album.isEmpty()) return null
        fun albumName(candidate: Album) = candidate.title ?: candidate.name ?: candidate.album
        val exactTitle = albums.filter { albumName(it).equals(album, ignoreCase = true) }
        val exactPool = exactTitle.ifEmpty {
            albums.filter { albumName(it)?.contains(album, ignoreCase = true) == true }
        }
        if (exactPool.isEmpty()) return null
        if (artist.isEmpty()) return exactPool.first()
        return exactPool.firstOrNull { it.artist.equals(artist, ignoreCase = true) }
            ?: exactPool.firstOrNull { it.artist?.contains(artist, ignoreCase = true) == true }
            ?: exactPool.first()
    }

    private fun handleSearchIntent(query: String?, autoPlay: Boolean) {
        val suggestions = SearchRecentSuggestions(
            this,
            SearchSuggestionProvider.AUTHORITY,
            SearchSuggestionProvider.MODE
        )
        suggestions.saveRecentQuery(query, null)

        val action = NavigationGraphDirections.toSearchFragment(query, autoPlay)
        findNavController(R.id.nav_host_fragment).navigate(action)
    }

    /** An album or a playlist that was tapped on a widget. */
    private fun openPage(intent: Intent) {
        val id = intent.getStringExtra(WidgetTaps.ID) ?: return
        val name = intent.getStringExtra(WidgetTaps.NAME)
        val playlist = intent.getBooleanExtra(WidgetTaps.PLAYLIST, false)
        val action = NavigationGraphDirections.toTrackCollection(
            id = id,
            isAlbum = !playlist,
            name = name,
            playlistId = id.takeIf { playlist },
            playlistName = name.takeIf { playlist }
        )
        findNavController(R.id.nav_host_fragment).navigate(action)
    }

    /**
     * Apply the customized language settings if needed
     */
    override fun attachBaseContext(newBase: Context?) {
        val locale = Settings.overrideLanguage
        if (locale.isNotEmpty()) {
            val localeUpdatedContext: ContextWrapper = LocaleHelper.wrap(newBase, locale)
            super.attachBaseContext(localeUpdatedContext)
        } else {
            super.attachBaseContext(newBase)
        }
    }

    private fun exit() {
        Timber.d("User choose to exit the app")

        lifecycleScope.launch {
            downloadManager.requestStop()
            playback.shutdown()
            finishAndRemoveTask()
        }
    }

    private fun showWelcomeDialog() {
        if (!UApp.instance!!.setupDialogDisplayed) {
            Settings.firstInstalledVersion = Util.getVersionCode(UApp.applicationContext())

            InfoDialog.Builder(this)
                .setTitle(R.string.main_welcome_title)
                .setMessage(R.string.main_welcome_text_demo)
                .setNegativeButton(R.string.main_welcome_cancel) { dialog, _ ->
                    UApp.instance!!.setupDialogDisplayed = true
                    // Go to the settings screen
                    dialog.dismiss()
                    findNavController(R.id.nav_host_fragment).navigate(R.id.serverSelectorFragment)
                }
                .setPositiveButton(R.string.common_ok) { dialog, _ ->
                    UApp.instance!!.setupDialogDisplayed = true
                    // Add the demo server. addDemoServer is a suspend function doing a
                    // database read/write, so it must not run on the main thread directly.
                    val activeServerProvider: ActiveServerProvider by inject()
                    lifecycleScope.launch {
                        val demoIndex = serverSettingsModel.addDemoServer()
                        activeServerProvider.setActiveServerByIndex(demoIndex)
                        findNavController(R.id.nav_host_fragment).navigate(R.id.mainFragment)
                    }
                    dialog.dismiss()
                }.show()
        }
    }

    private fun setUncaughtExceptionHandler() {
        val handler = Thread.getDefaultUncaughtExceptionHandler()
        if (handler !is UncaughtExceptionHandler) {
            Thread.setDefaultUncaughtExceptionHandler(UncaughtExceptionHandler(this))
        }
    }

    private fun showNowPlaying() {
        if (!Settings.showNowPlaying) {
            hideNowPlaying()
            return
        }

        // The logic for nowPlayingHidden is that the user can dismiss NowPlaying with a gesture,
        // and when the MediaPlayerService requests that it should be shown, it returns
        nowPlayingHidden = false
        // Do not show for Player fragment
        if (currentFragmentId == R.id.playerFragment) {
            hideNowPlaying()
            return
        }

        if (nowPlayingView != null) {
            // Whatever the player's state: a song that failed to load, such as one from the
            // server without a connection, is still the way back to the queue.
            if (playback.snapshot.value.currentMediaItem != null) {
                nowPlayingView?.visibility = View.VISIBLE
            } else {
                hideNowPlaying()
            }
        }
    }

    private fun hideNowPlaying() {
        nowPlayingView?.visibility = View.GONE
    }

    /** To be called on every navigation, before the new screen shows. */
    private fun copyScreenBehindPlayer(controller: NavController) {
        // Only on the way in: on the way back, the picture is still the right one.
        val opened = controller.previousBackStackEntry?.id == currentEntryId
        pageMotion.from = sideOf(controller.currentDestination?.id, opened)
        currentEntryId = controller.currentBackStackEntry?.id
        if (controller.currentDestination?.id == R.id.playerFragment && opened) {
            BehindPlayer.take(window, findViewById(R.id.navigation_content))
        }
    }

    /** The player has its own way in and out, and the first page is just there. */
    private fun sideOf(next: Int?, opened: Boolean): PageMotion.From? {
        val player = R.id.playerFragment
        if (currentFragmentId == 0 || currentFragmentId == player || next == player) return null
        val tabs = findViewById<BottomNavigationView>(R.id.bottom_nav).menu.children
            .map { it.itemId }.toList()
        val now = tabs.indexOf(currentFragmentId)
        val place = tabs.indexOf(next)
        return when {
            now >= 0 && place >= 0 -> PageMotion.side(now, place)
            opened -> PageMotion.From.BELOW
            else -> PageMotion.From.ABOVE
        }
    }

    private fun updateSystemBarAppearance() {
        // The player is dark in every theme.
        val light = currentFragmentId != R.id.playerFragment && MaterialColors.isColorLight(
            themeColor(com.google.android.material.R.attr.colorSurfaceContainer)
        )
        val controller = WindowCompat.getInsetsController(window, window.decorView)
        controller.isAppearanceLightStatusBars = light
        controller.isAppearanceLightNavigationBars = light
    }

    private var keyboardOpen = false

    private fun setupInsets() {
        val bottomBarPadding = bottomBar!!.paddingBottom
        val content = findViewById<View>(R.id.navigation_content)
        ViewCompat.setOnApplyWindowInsetsListener(content) { view, insets ->
            val bars = insets.getInsets(
                WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout()
            )
            // With the keyboard open, the tabs and mini player step aside so form buttons
            // (Save, Test) stay reachable, and the content stops above the keyboard.
            keyboardOpen = insets.isVisible(WindowInsetsCompat.Type.ime())
            val bottom = when {
                keyboardOpen -> insets.getInsets(WindowInsetsCompat.Type.ime()).bottom
                bottomBarHidden() && currentFragmentId != R.id.playerFragment -> bars.bottom
                else -> 0
            }
            view.setPadding(bars.left, bars.top, bars.right, bottom)
            findViewById<PageBackdrop>(R.id.page_backdrop).inset = bars.top
            placeBottomBar()
            // The bottom bar sits over the system navigation bar; the player screen, which
            // hides the bottom bar, takes the same inset itself.
            bottomBar?.let {
                it.setPadding(
                    it.paddingLeft,
                    it.paddingTop,
                    it.paddingRight,
                    bottomBarPadding + bars.bottom
                )
            }
            WindowInsetsCompat.Builder(insets)
                .setInsets(
                    WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout(),
                    Insets.of(0, 0, 0, bars.bottom)
                )
                .build()
        }
    }

    private fun placeBottomBar() {
        bottomBar?.isVisible = !bottomBarHidden()
        syncBar?.hidden = bottomBarHidden()
    }

    /** The tabs and mini player hide on the player, the server form, and over the keyboard. */
    private fun bottomBarHidden(): Boolean = keyboardOpen ||
        currentFragmentId == R.id.playerFragment ||
        currentFragmentId == R.id.editServerFragment

    /**
     * The bottom tabs. Each tab keeps its own back stack (NavigationUI); tapping the tab you
     * are on goes back to that tab's first screen.
     */
    private fun setupBottomNav(navController: NavController) {
        val bottomNav = findViewById<BottomNavigationView>(R.id.bottom_nav)
        // The bar around it already takes the system inset; don't pad for it twice.
        ViewCompat.setOnApplyWindowInsetsListener(bottomNav) { _, insets -> insets }
        bottomNav.setupWithNavController(navController)
        // A tab can come back at a list that several tabs share, such as Albums. NavigationUI
        // then reports "not selected" and the old tab stays lit, so always select the tapped one.
        bottomNav.setOnItemSelectedListener { item ->
            item.onNavDestinationSelected(navController)
            true
        }
        bottomNav.setOnItemReselectedListener { item ->
            if (navController.currentDestination?.id == item.itemId) {
                showTop()
            } else if (!navController.popBackStack(item.itemId, false)) {
                item.onNavDestinationSelected(navController)
            }
        }
    }

    private fun showTop() {
        when (val page = host?.childFragmentManager?.primaryNavigationFragment) {
            is LibraryFragment -> page.showTop()
            is MultiListFragment<*> -> page.listView?.scrollToPosition(0)
            else -> page?.view?.scrollTo(0, 0)
        }
    }

    /** Settings' Exit row: stop playback and downloads and close the app. */
    fun exitApp() {
        setResult(Constants.RESULT_CLOSE_ALL)
        finish()
        exit()
    }

    private fun setMenuForServerCapabilities() {
        val activeServer = activeServerProvider.getActiveServer()

        // Note: Offline capabilities are defined in ActiveServerProvider, offlineServer.
        // If you add Offline support for some of these features you need
        // to switch the boolean to true there.
        bookmarksMenuItem?.isVisible = activeServer.bookmarkSupport != false
        sharesMenuItem?.isVisible = activeServer.shareSupport != false
        podcastsMenuItem?.isVisible = activeServer.podcastSupport != false
        videoMenuItem?.isVisible = activeServer.videoSupport != false
    }
}
