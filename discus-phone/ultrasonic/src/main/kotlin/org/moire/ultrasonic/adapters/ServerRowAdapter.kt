package org.moire.ultrasonic.adapters

import android.content.Context
import android.view.LayoutInflater
import android.view.Menu
import android.view.MenuItem
import android.view.View
import android.view.ViewGroup
import android.widget.BaseAdapter
import android.widget.ImageButton
import android.widget.ImageView
import android.widget.PopupMenu
import android.widget.TextView
import androidx.core.content.ContextCompat
import androidx.core.view.isInvisible
import androidx.core.view.isVisible
import org.moire.ultrasonic.R
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.ServerSetting
import org.moire.ultrasonic.model.ServerSettingsModel
import org.moire.ultrasonic.util.ServerColor

/**
 * Row Adapter to be used in the Server List
 * Converts a Server Setting into a displayable Row, and sets up the Row's context menu
 * clicking the row.
 */
internal class ServerRowAdapter(
    private var context: Context,
    passedData: Array<ServerSetting>,
    private val model: ServerSettingsModel,
    private val activeServerProvider: ActiveServerProvider,
    private val serverDeletedCallback: (Int) -> Unit,
    private val serverEditRequestedCallback: (Int) -> Unit
) : BaseAdapter() {

    private var data: MutableList<ServerSetting> = mutableListOf()

    init {
        setData(passedData)
    }

    companion object {
        private const val MENU_ID_EDIT = 1
        private const val MENU_ID_DELETE = 2
        private const val MENU_ID_UP = 3
        private const val MENU_ID_DOWN = 4
    }

    var inflater: LayoutInflater =
        context.getSystemService(Context.LAYOUT_INFLATER_SERVICE) as LayoutInflater

    fun setData(data: Array<ServerSetting>) {
        this.data.clear()

        // Show the offline server as well
        this.data.add(activeServerProvider.offlineServer)

        this.data.addAll(data)
        notifyDataSetChanged()
    }

    fun nameOf(id: Int): String? = data.firstOrNull { it.id == id }?.name

    override fun getCount(): Int = data.size

    override fun getItem(position: Int): Any = data[position]

    override fun getItemId(position: Int): Long = position.toLong()

    /**
     * Creates the Row representation of a Server Setting
     */
    override fun getView(pos: Int, convertView: View?, parent: ViewGroup?): View? {
        var vi: View? = convertView
        if (vi == null) vi = inflater.inflate(R.layout.server_row, parent, false)

        val text = vi?.findViewById<TextView>(R.id.server_name)
        val description = vi?.findViewById<TextView>(R.id.server_description)
        val image = vi?.findViewById<ImageView>(R.id.server_image)
        val serverMenu = vi?.findViewById<ImageButton>(R.id.server_menu)
        val inUse = vi?.findViewById<View>(R.id.server_in_use)
        val setting = data.singleOrNull { t -> t.index == pos }
        val offline = setting?.id == ActiveServerProvider.OFFLINE_DB_ID

        text?.text = setting?.name ?: ""
        description?.text = if (offline) {
            context.getString(R.string.server_selector_offline_details)
        } else {
            setting?.url ?: ""
        }
        inUse?.isVisible = pos == activeServerProvider.getActiveServer().index
        serverMenu?.isInvisible = offline || setting == null

        val icon = ContextCompat.getDrawable(
            context,
            if (offline) R.drawable.ic_menu_screen_on_off else R.drawable.ic_menu_server
        )?.mutate()
        val background = ContextCompat.getDrawable(context, R.drawable.circle)?.mutate()
        icon?.setTint(ServerColor.getForegroundColor(context, setting?.color))
        background?.setTint(ServerColor.getBackgroundColor(context, setting?.color))
        image?.setImageDrawable(icon)
        image?.background = background
        serverMenu?.setOnClickListener { view -> serverMenuClick(view, pos) }

        return vi
    }

    /**
     * Builds the Context Menu of a row when the "more" icon is clicked
     */
    private fun serverMenuClick(view: View, position: Int) {
        val menu = PopupMenu(context, view)
        val firstServer = 1
        val lastServer = count - 1

        menu.menu.add(
            Menu.NONE,
            MENU_ID_EDIT,
            Menu.NONE,
            context.getString(R.string.server_menu_edit)
        )

        menu.menu.add(
            Menu.NONE,
            MENU_ID_DELETE,
            Menu.NONE,
            context.getString(R.string.server_menu_delete)
        )

        if (position != firstServer) {
            menu.menu.add(
                Menu.NONE,
                MENU_ID_UP,
                Menu.NONE,
                context.getString(R.string.server_menu_move_up)
            )
        }

        if (position != lastServer) {
            menu.menu.add(
                Menu.NONE,
                MENU_ID_DOWN,
                Menu.NONE,
                context.getString(R.string.server_menu_move_down)
            )
        }

        menu.show()

        menu.setOnMenuItemClickListener { menuItem -> popupMenuItemClick(menuItem, position) }
    }

    /**
     * Handles the click on a context menu item
     */
    private fun popupMenuItemClick(menuItem: MenuItem, position: Int): Boolean {
        when (menuItem.itemId) {
            MENU_ID_EDIT -> {
                serverEditRequestedCallback.invoke(position)
                return true
            }

            MENU_ID_DELETE -> {
                val server = getItem(position) as ServerSetting
                serverDeletedCallback.invoke(server.id)
                return true
            }

            MENU_ID_UP -> {
                model.moveItemUp(position)
                return true
            }

            MENU_ID_DOWN -> {
                model.moveItemDown(position)
                return true
            }

            else -> return false
        }
    }
}
